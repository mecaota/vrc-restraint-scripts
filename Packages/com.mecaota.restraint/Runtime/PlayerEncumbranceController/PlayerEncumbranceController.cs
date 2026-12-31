using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon.Common;

/// <summary>
/// ローカルプレイヤーの移動速度・ジャンプ・重力の制限を複数ギミックから重ね掛けし、動きにくさ（0〜255）も管理する。
/// PlayerObject ルートに置かれた複製がまとめ役（元の値の保存・復元と動きにくさ同期）、その他が窓口（SendCustomEvent 入口）となる。
/// Hold で項目ごとの最小制限を適用し、最後の Release で元の値へ復元する（詳細は Runtime/PlayerEncumbranceController/readme.md）。
/// </summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class PlayerEncumbranceController : UdonSharpBehaviour
{
    // Hold で該当項目を変更しないことを示すセンチネル値
    public const float Free = -1f;
    public const int MaxHolders = 16;
    private const string AmountParameter = "Amount";
    private const string ImmobileParameter = "Immobile";
    private const int MaxAmount = 255;
    private const float SyncDelay = .2f;
    // VR もがき判定: 目線の高さ 1.6m 換算での手のしきい値速度 (m/s) と同一手での最小判定間隔 (秒)
    private const float ShakeSpeed = 1.2f;
    private const float MinStrokeGap = .06f;

    [Header("まとめ役の設定(窓口では使わない)")]
    [Tooltip("元の重力がほぼ0(飛行中など)だったときに、解除で戻す重力")]
    public float fallbackGravity = 1f;

    [Header("速度の倍率(1 = 元の速度、0.5 = 半分、0 = 移動できない)")]
    [Tooltip("元の速度。ResetSpeed でこの倍率に戻す。最初もこの倍率から始まる")]
    public float defaultRatio = 1f;

    [Tooltip("SetSpeed でこの倍率にする")]
    public float setRatio = .5f;

    [Tooltip("AddSpeed / SubtractSpeed で増やす・減らす量")]
    public float stepRatio = .25f;

    [Tooltip("掛ける倍率の下限。増減で範囲の外に出た分は覚えておき、掛けるときだけこの範囲に収める")]
    public float minRatio = 0f;

    [Tooltip("掛ける倍率の上限")]
    public float maxRatio = 1f;

    [Header("RestraintCore(任意)")]
    [Tooltip("設定すると、この Core に自分が装着されたら SetSpeed、外れたら ResetSpeed する。Core の receivers にこの部品を入れる")]
    public RestraintCore core;

    [Tooltip("反応する装着元ID(channel)。-1 ならどの装着元にも反応する")]
    public int channel = RestraintCore.CHANNEL_ANY;

    [Header("動きにくさ(まとめ役だけが使う)")]
    [Tooltip("この値以上で移動もジャンプもできない。それより下は値に比例して遅くなる(1 以上に丸める)")]
    [UdonSynced] public int immobileAt = 32;

    [Tooltip("もがき 1 回で減らす量")]
    public int recoverAmount = 2;

    [Tooltip("値 ÷ 255 を float の Amount に、値 ≥ immobileAt を bool の Immobile に入れる Animator。空なら何もしない")]
    public Animator animator;

    [UdonSynced] private int amount;
    // 本人クライアントの移動速度にのみ効くため同期対象外
    private bool locked;

    // 末尾の +1 枠はまとめ役自身（動きにくさ・_Lock 用）の専用スロット
    private UdonSharpBehaviour[] holders = new UdonSharpBehaviour[MaxHolders + 1];
    private float[] moves = new float[MaxHolders + 1], jumps = new float[MaxHolders + 1], gravities = new float[MaxHolders + 1];
    private int count;
    private VRCPlayerApi local;
    private float baseWalk, baseRun, baseStrafe, baseJump, baseGravity;
    private float appliedWalk, appliedRun, appliedStrafe, appliedJump, appliedGravity;
    private bool moveSet, jumpSet, gravitySet;
    private PlayerEncumbranceController hub;
    private float ratio;
    private bool started;
    private bool coreHeld;
    private bool retryPending;
    private float syncAt = -1f;
    private bool tracking;
    private Vector3[] lastHand = new Vector3[2];
    private Vector3[] lastFast = new Vector3[2];
    private float[] lastStrokeAt = new float[2];
    private int[] keySign = new int[2]; // 軸ごとの移動入力符号（-1 / 0 / 1）

    // ローカルプレイヤーの PlayerObject 複製からまとめ役を取得（未複製時は null）
    public static PlayerEncumbranceController Resolve(PlayerEncumbranceController cached)
    {
        if (cached != null) return cached;
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return null;
        GameObject[] objects = Networking.GetPlayerObjects(player);
        if (objects == null) return null;
        for (int i = 0; i < objects.Length; i++)
        {
            if (objects[i] == null) continue;
            PlayerEncumbranceController found = objects[i].GetComponent<PlayerEncumbranceController>();
            if (found != null) return found;
        }
        return null;
    }

    // 有効化時に倍率と（まとめ役なら）動きにくさを再適用
    private void OnEnable()
    {
        if (!started) { started = true; ratio = defaultRatio; }
        ApplySpeed();
        ResyncCore();
    }

    // 無効中はイベントを受信できないため、自身の制限枠だけ外して倍率と動きにくさは保持
    private void OnDisable()
    {
        retryPending = false;
        tracking = false;
        if (hub != null) hub.Release(this);
    }

    // move/jump は倍率、gravity は絶対値（Free で無変更）。外部上書きの検出を兼ねて毎フレーム呼び出し可
    public void Hold(UdonSharpBehaviour holder, float move, float jump, float gravity)
    {
        if (!IsHub()) { if (hub != null) hub.Hold(holder, move, jump, gravity); return; }
        if (holder == null || !Ready()) return;
        int i = IndexOf(holder);
        if (i < 0)
        {
            if (count >= (holder == this ? holders.Length : MaxHolders)) return;
            if (count == 0) SaveBase();
            i = count++;
            holders[i] = holder;
        }
        else if (moves[i] == move && jumps[i] == jump && gravities[i] == gravity && !Overwritten()) return;
        moves[i] = move; jumps[i] = jump; gravities[i] = gravity;
        Apply(false);
    }

    // holder の制限を解除。最後の 1 件なら本コンポーネント設定値のままの項目のみ復元
    public void Release(UdonSharpBehaviour holder)
    {
        if (IsHub()) Remove(holder, false);
        else if (hub != null) hub.Release(holder);
    }

    // holder の制限を解除。最後の 1 件なら外部変更分も含め強制復元（元の重力が 0.01 未満なら fallbackGravity）
    public void ReleaseAndRestore(UdonSharpBehaviour holder)
    {
        if (IsHub()) Remove(holder, true);
        else if (hub != null) hub.ReleaseAndRestore(holder);
    }

    public bool Holds(UdonSharpBehaviour holder)
    {
        if (!IsHub()) return hub != null && hub.Holds(holder);
        return IndexOf(holder) >= 0;
    }

    // 制限前のプレイヤー本来の値（未制限時は現在値）
    public float BaseRun()
    {
        if (!IsHub() && hub != null) return hub.BaseRun();
        return count > 0 ? baseRun : (Ready() ? local.GetRunSpeed() : 0f);
    }

    public float BaseWalk()
    {
        if (!IsHub() && hub != null) return hub.BaseWalk();
        return count > 0 ? baseWalk : (Ready() ? local.GetWalkSpeed() : 0f);
    }

    // 元の重力（0.01 未満＝飛行中などは fallbackGravity を返す）
    public float BaseGravity()
    {
        if (!IsHub() && hub != null) return hub.BaseGravity();
        float g = count > 0 ? baseGravity : (Ready() ? local.GetGravityStrength() : 1f);
        return g < .01f ? fallbackGravity : g;
    }

    // 現在要求中の移動倍率（Free を除く最小値、未制限時は 1。外部上書き後の実速度ではない）
    public float HeldMove()
    {
        if (!IsHub() && hub != null) return hub.HeldMove();
        return HeldRatio(moves, count);
    }

    // 現在要求中のジャンプ倍率（Free を除く最小値、未制限時は 1。外部上書き後の実速度ではない）
    public float HeldJump()
    {
        if (!IsHub() && hub != null) return hub.HeldJump();
        return HeldRatio(jumps, count);
    }

    // setRatio を適用（SendCustomEvent 可）
    public void SetSpeed() { ratio = setRatio; ApplySpeed(); }

    // stepRatio 分だけ加算（SendCustomEvent 可）
    public void AddSpeed() { ratio += stepRatio; ApplySpeed(); }

    // stepRatio 分だけ減算（SendCustomEvent 可）
    public void SubtractSpeed() { ratio -= stepRatio; ApplySpeed(); }

    // defaultRatio へ復帰し範囲外蓄積を破棄（SendCustomEvent 可）
    public void ResetSpeed() { ratio = defaultRatio; ApplySpeed(); }

    // 範囲クランプ後の現在倍率（動きにくさは含まない）
    public float GetRatio() { return Mathf.Clamp(ratio, minRatio, maxRatio); }

    public void OnBoneAttach() { ResyncCore(); }

    public void OnBoneDetach() { ResyncCore(); }

    // 動きにくさを delta 分増減（本人のまとめ役かつ有効時のみ動作。delta == 0 でも Animator 更新と同期予約を行う）
    public void _Add(int delta)
    {
        if (!IsHub() || !enabled || !gameObject.activeInHierarchy) return;
        int next = Mathf.Clamp(amount + Mathf.Clamp(delta, -MaxAmount, MaxAmount), 0, MaxAmount);
        if (next != amount || delta == 0)
        {
            amount = next;
            ApplyAnimator();
            if (syncAt < 0f) syncAt = Time.time + SyncDelay;
        }
        ApplySpeed();
    }

    // リスポーンまたは _Reset まで動きにくさに関わらず移動・ジャンプを停止（窓口からもまとめ役へ転送）
    public void _Lock()
    {
        if (!IsHub()) { if (hub != null) hub._Lock(); return; }
        locked = true;
        ApplySpeed();
    }

    // 動きにくさを 0 にし _Lock を解除（無効時は _Lock 解除のみ反映し amount は戻らない）
    public void _Reset() { locked = false; _Add(-MaxAmount); }

    public override void OnDeserialization() { ApplyAnimator(); }

    public override void OnPlayerRespawn(VRCPlayerApi player)
    {
        if (!Utilities.IsValid(player) || !player.isLocal) return;
        // まとめ役側の全ホルダーを解除
        if (count > 0)
        {
            for (int i = 0; i < count; i++) holders[i] = null;
            count = 0;
            Apply(false);
        }
        _Reset();
        // OnPlayerRespawn の発火順が不定のため、次フレームで現在の倍率を再適用
        SendCustomEventDelayedFrames(nameof(_ReapplySpeed), 1);
    }

    public void _ReapplySpeed() { ApplySpeed(); }

    private void Update()
    {
        if (syncAt >= 0f && Time.time >= syncAt) { syncAt = -1f; RequestSerialization(); }
        // VR のもがき判定のみ Update で計測（デスクトップは移動キー入力イベントで計測）
        if (locked || !IsHub() || !Ready() || !local.IsUserInVR()) { tracking = false; return; }
        Struggle();
    }

    // 自身がまとめ役なら true。窓口なら hub にまとめ役を解決（未複製時は null）
    private bool IsHub()
    {
        hub = Resolve(hub);
        return hub == this;
    }

    // 倍率と（まとめ役なら）動きにくさを制限として適用。無効時はスキップ（OnEnable で再適用）
    private void ApplySpeed()
    {
        if (!enabled || !gameObject.activeInHierarchy) return;
        float move = GetRatio(), jump = Free;
        bool self = IsHub();
        int value = self ? amount : 0;
        int at = Mathf.Max(immobileAt, 1);
        if ((self && locked) || value >= at) { move = 0f; jump = 0f; }
        else if (value > 0) move = Mathf.Min(move, 1f - (float)value / at);
        if (jump == Free && Mathf.Abs(move - 1f) < .0001f) { Release(this); return; }
        Hold(this, Mathf.Max(move, 0f), jump, Free);
        // PlayerObject 未複製の間は 1 秒間隔でまとめ役取得と再適用を試行
        if (hub == null && !retryPending)
        {
            retryPending = true;
            SendCustomEventDelayedSeconds(nameof(_RetrySpeed), 1f);
        }
    }

    public void _RetrySpeed()
    {
        retryPending = false;
        ApplySpeed();
    }

    // Core に自分が装着されたら SetSpeed、外れたら ResetSpeed（状態変化時のみ）
    private void ResyncCore()
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        bool held = core != null && Utilities.IsValid(player) && core.IsAttachedOnChannel(channel) && core.targetPlayerId == player.playerId;
        if (held == coreHeld) return;
        coreHeld = held;
        if (held) SetSpeed();
        else ResetSpeed();
    }

    private bool Ready()
    {
        if (!Utilities.IsValid(local)) local = Networking.LocalPlayer;
        return Utilities.IsValid(local);
    }

    private void ApplyAnimator()
    {
        if (animator == null) return;
        animator.SetFloat(AmountParameter, amount / (float)MaxAmount);
        animator.SetBool(ImmobileParameter, amount >= Mathf.Max(immobileAt, 1));
    }

    private int IndexOf(UdonSharpBehaviour holder)
    {
        for (int i = 0; i < count; i++) if (holders[i] == holder) return i;
        return -1;
    }

    private void Remove(UdonSharpBehaviour holder, bool force)
    {
        int i = IndexOf(holder);
        if (i < 0 || !Ready()) return;
        count--;
        holders[i] = holders[count]; moves[i] = moves[count]; jumps[i] = jumps[count]; gravities[i] = gravities[count];
        holders[count] = null;
        Apply(force);
    }

    private void SaveBase()
    {
        baseWalk = local.GetWalkSpeed(); baseRun = local.GetRunSpeed(); baseStrafe = local.GetStrafeSpeed();
        baseJump = local.GetJumpImpulse(); baseGravity = local.GetGravityStrength();
        moveSet = false; jumpSet = false; gravitySet = false;
    }

    private static bool Same(float current, float applied) { return Mathf.Abs(current - applied) < .001f; }

    // values の先頭 count 件から Free（負値）を除く最小値を返す。全件 Free または 0 件なら Free。
    // Apply と HeldMove / HeldJump が同一ロジックを共有するための pure static 関数。
    public static float StrongestHold(float[] values, int count)
    {
        float result = Free;
        if (values == null) return result;
        int n = Mathf.Min(count, values.Length);
        for (int i = 0; i < n; i++)
        {
            if (values[i] >= 0f) result = result < 0f ? values[i] : Mathf.Min(result, values[i]);
        }
        return result;
    }

    // StrongestHold と同様だが、未制限時（全件 Free または 0 件）は 1f を返す
    public static float HeldRatio(float[] values, int count)
    {
        float held = StrongestHold(values, count);
        return held < 0f ? 1f : held;
    }

    private bool Overwritten()
    {
        return (moveSet && (!Same(local.GetWalkSpeed(), appliedWalk) || !Same(local.GetRunSpeed(), appliedRun) || !Same(local.GetStrafeSpeed(), appliedStrafe)))
            || (jumpSet && !Same(local.GetJumpImpulse(), appliedJump))
            || (gravitySet && !Same(local.GetGravityStrength(), appliedGravity));
    }

    // 各項目に最も強い制限（最小値）を適用。制限が消えた項目は、このコンポーネントが設定した値のままの場合（または force 時）のみ元の値へ戻す
    private void Apply(bool force)
    {
        float move = StrongestHold(moves, count), jump = StrongestHold(jumps, count), gravity = StrongestHold(gravities, count);
        if (move >= 0f)
        {
            appliedWalk = baseWalk * move; appliedRun = baseRun * move; appliedStrafe = baseStrafe * move;
            local.SetWalkSpeed(appliedWalk); local.SetRunSpeed(appliedRun); local.SetStrafeSpeed(appliedStrafe);
            moveSet = true;
        }
        else if (moveSet)
        {
            if (force || Same(local.GetWalkSpeed(), appliedWalk)) local.SetWalkSpeed(baseWalk);
            if (force || Same(local.GetRunSpeed(), appliedRun)) local.SetRunSpeed(baseRun);
            if (force || Same(local.GetStrafeSpeed(), appliedStrafe)) local.SetStrafeSpeed(baseStrafe);
            moveSet = false;
        }
        if (jump >= 0f) { appliedJump = baseJump * jump; local.SetJumpImpulse(appliedJump); jumpSet = true; }
        else if (jumpSet)
        {
            if (force || Same(local.GetJumpImpulse(), appliedJump)) local.SetJumpImpulse(baseJump);
            jumpSet = false;
        }
        if (gravity >= 0f) { appliedGravity = gravity; local.SetGravityStrength(appliedGravity); gravitySet = true; }
        else if (gravitySet)
        {
            // 初回 Hold 時に重力が 0.01 未満（飛行中）だった場合、解除後も無重力が残らないよう fallbackGravity へ戻す
            if (force || Same(local.GetGravityStrength(), appliedGravity)) local.SetGravityStrength(baseGravity < .01f ? fallbackGravity : baseGravity);
            gravitySet = false;
        }
    }

    // VR もがき計測: 手の素早い反転を 1 回としてカウント
    private void Struggle()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;
        // プレイスペース基準で計測し、移動・旋回・運搬による誤検知を防止
        VRCPlayerApi.TrackingData origin = local.GetTrackingData(VRCPlayerApi.TrackingDataType.Origin);
        Quaternion toSpace = Quaternion.Inverse(origin.rotation);
        float scale = 1.6f / Mathf.Max(local.GetAvatarEyeHeightAsMeters(), .1f);
        for (int h = 0; h < 2; h++)
        {
            VRCPlayerApi.TrackingData hand = local.GetTrackingData(h == 0 ? VRCPlayerApi.TrackingDataType.LeftHand : VRCPlayerApi.TrackingDataType.RightHand);
            Vector3 p = toSpace * (hand.position - origin.position) * scale;
            if (!tracking) lastFast[h] = Vector3.zero;
            else
            {
                Vector3 v = (p - lastHand[h]) / dt;
                float speed = v.magnitude;
                if (speed > 20f) lastFast[h] = Vector3.zero; // トラッキング飛びを除外
                else if (speed >= ShakeSpeed)
                {
                    Vector3 dir = v / speed;
                    // 直前の速い移動方向と逆転した最初のフレームでカウント
                    if (lastFast[h] != Vector3.zero && Vector3.Dot(dir, lastFast[h]) < -.3f && Time.time - lastStrokeAt[h] >= MinStrokeGap)
                    {
                        lastStrokeAt[h] = Time.time;
                        if (recoverAmount != 0) _Add(-recoverAmount); // 0 でも振った時刻は残す
                    }
                    lastFast[h] = dir;
                }
            }
            lastHand[h] = p;
        }
        tracking = true;
    }

    // デスクトップもがき計測: 移動軸の新規倒し込みを 1 回としてカウント
    public override void InputMoveHorizontal(float value, UdonInputEventArgs args) { MoveKey(0, value); }
    public override void InputMoveVertical(float value, UdonInputEventArgs args) { MoveKey(1, value); }

    // 0.3〜0.5 間にヒステリシスを設け、半端なスティック入力での連続カウントを防止
    private void MoveKey(int axis, float value)
    {
        int sign = value >= .5f ? 1 : value <= -.5f ? -1 : Mathf.Abs(value) < .3f ? 0 : keySign[axis];
        bool pressed = sign != 0 && sign != keySign[axis];
        keySign[axis] = sign;
        if (!pressed || locked || recoverAmount == 0 || !IsHub() || !Ready() || local.IsUserInVR()) return;
        _Add(-recoverAmount);
    }
}
