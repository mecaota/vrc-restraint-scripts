using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;
using VRC.Udon.Common.Interfaces;
using VRC.SDK3.UdonNetworkCalling;

/// <summary>
/// 拘束ギミックの基幹コンポーネント。装着状態（プレイヤー・ボーン・オフセット・channel）を Manual 同期し、
/// 自身のボーン追従と装着／解除イベントの発火を行う（詳細は Runtime/Core/readme.md）。
/// 同一 GameObject 上の他 UdonBehaviour は Manual 同期に揃え、GameObject は常時アクティブにする。
/// </summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class RestraintCore : UdonSharpBehaviour
{
    /// <summary>同一 GameObject 上の他 UdonBehaviour へ送る固定イベント名（装着）</summary>
    public const string EVENT_ATTACH = "OnBoneAttach";
    /// <summary>同一 GameObject 上の他 UdonBehaviour へ送る固定イベント名（解除）</summary>
    public const string EVENT_DETACH = "OnBoneDetach";
    public const int NO_PLAYER = -1;
    /// <summary>追従器の channel に指定すると、すべての装着元（channel）に反応する</summary>
    public const int CHANNEL_ANY = -1;

    [Header("ターゲット設定")]
    [Tooltip("ボーン未指定で装着したとき(AttachLocalPlayer / Attach / Toggle)に使うボーン")]
    public HumanBodyBones defaultBone = HumanBodyBones.Hips;

    [Tooltip("装着元ID(channel)の既定値。複数のギミックが同じ Core プールを共有するとき、どのギミックが装着したかを同期し、追従器が自分の channel の装着だけに反応できるようにする")]
    public int defaultChannel = 0;

    [Header("位置追従設定(この GameObject 自身)")]
    [Tooltip("自身の位置をボーンに追従させるか。ハブ専用なら OFF")]
    public bool followPosition = true;

    [Tooltip("装着時の自身の位置・回転をボーン基準のオフセットとして記録するか。OFF なら下の固定オフセットを使う")]
    public bool captureOffsetOnAttach = false;

    [Tooltip("固定の位置オフセット(ボーン座標系、m)。captureOffsetOnAttach=OFF のとき使用")]
    public Vector3 positionOffset = Vector3.zero;

    [Header("回転追従設定")]
    [Tooltip("自身の回転をボーンに追従させるか")]
    public bool followRotation = false;

    [Tooltip("固定の回転オフセット(Euler角、ボーン座標系)。captureOffsetOnAttach=OFF のとき使用")]
    public Vector3 rotationOffset = Vector3.zero;

    [Header("スケール追従設定")]
    [Tooltip("アバターの身長に応じて自身をスケールするか")]
    public bool followScale = false;

    [Tooltip("この目線の高さ(m)のとき scaleMultiplier が等倍で適用される")]
    public float referenceEyeHeight = 2f;

    [Tooltip("身長スケールに掛ける倍率")]
    public Vector3 scaleMultiplier = Vector3.one;

    [Header("占有")]
    [Tooltip("他のプレイヤーを装着中でも別のプレイヤーで上書きを許すか。OFF なら占有中の Attach は無視される")]
    public bool allowReplace = false;

    [Header("解除")]
    [Tooltip("対象プレイヤーがリスポーンしたら解除するか")]
    public bool detachOnRespawn = true;

    [Tooltip("解除時に初期の位置・回転・スケール(ローカル)へ戻すか")]
    public bool resetOnDetach = true;

    [Header("イベント通知")]
    [Tooltip("receivers への通知方法。Self=各クライアントでローカル送信(推奨。ApplyState は全員で走るので全員に届く)。All/Owner/Others はオーナーのクライアントだけがネットワーク送信する")]
    public NetworkEventTarget networkEventTarget = NetworkEventTarget.Self;

    [Tooltip("装着/解除を通知する UdonBehaviour。追従器(PlayerBoneConstraint 等)や FukuroUdon のコンポーネントを入れる")]
    public UdonBehaviour[] receivers = new UdonBehaviour[0];

    [Tooltip("装着時に receivers へ送るイベント名。空なら送らない")]
    public string attachEventName = EVENT_ATTACH;

    [Tooltip("解除時に receivers へ送るイベント名。空なら送らない")]
    public string detachEventName = EVENT_DETACH;

    [Tooltip("同じ GameObject 上の他の UdonBehaviour へ OnBoneAttach / OnBoneDetach を自動送信するか(配線不要)。receivers と重複登録しないこと")]
    public bool notifySiblings = true;

    [Header("SendCustomEvent 用引数")]
    [Tooltip("AttachRequested が装着するプレイヤーID。SendCustomEvent は引数を持てないので先に設定してから呼ぶ")]
    public int requestedPlayerId = NO_PLAYER;

    [Tooltip("AttachRequested / SetBoneRequested が使うボーン")]
    public HumanBodyBones requestedBone = HumanBodyBones.Hips;

    [Tooltip("AttachRequested が使う装着元ID(channel)")]
    public int requestedChannel = 0;

    // 読み取り専用の同期ミラー（非アクティブ時も外部から参照できるようフィールド公開。書き込み禁止）
    [HideInInspector] public int targetPlayerId = NO_PLAYER;
    [HideInInspector] public HumanBodyBones targetBone = HumanBodyBones.Hips;
    /// <summary>現在の装着元 ID（channel）のミラー。未装着時は直前の値が残るため targetPlayerId と併せて確認する</summary>
    [HideInInspector] public int channel = 0;

    // 同期状態の正本（オーナー取得と RequestSerialization を対にして更新）
    [UdonSynced] private int _syncPlayerId = NO_PLAYER;
    [UdonSynced] private byte _syncBone = (byte)HumanBodyBones.Hips;
    [UdonSynced] private Vector3 _syncPosOffset = Vector3.zero;
    [UdonSynced] private Quaternion _syncRotOffset = Quaternion.identity;
    [UdonSynced] private int _syncChannel = 0;

    // 実行時状態
    private int _appliedPlayerId = NO_PLAYER; // 最後にイベントを発火した playerId（遷移検出用）
    private int _appliedChannel; // 最後にイベントを発火した channel（同一プレイヤーの付け替え検出用）
    private VRCPlayerApi _playerCache;
    private VRCPlayerApi _localPlayer;
    private Vector3 _initialLocalPosition;
    private Quaternion _initialLocalRotation;
    private Vector3 _initialLocalScale;
    private UdonBehaviour[] _siblings = new UdonBehaviour[0];
    private bool _initialized = false;

    // ------------------------------------------------------------------ 初期化・ライフサイクル

    private void Initialize()
    {
        if (_initialized) { return; }
        _initialized = true;
        _localPlayer = Networking.LocalPlayer;
        _initialLocalPosition = transform.localPosition;
        _initialLocalRotation = transform.localRotation;
        _initialLocalScale = transform.localScale;
        CollectSiblings();
    }

    // 同一 GameObject 上の他 UdonBehaviour（自分以外）を通知対象として収集
    private void CollectSiblings()
    {
        UdonBehaviour[] all = GetComponents<UdonBehaviour>();
        if (all == null) { _siblings = new UdonBehaviour[0]; return; }
        int index = System.Array.IndexOf(all, this);
        if (index < 0) { _siblings = all; return; }
        UdonBehaviour[] others = new UdonBehaviour[all.Length - 1];
        if (index > 0) { System.Array.Copy(all, 0, others, 0, index); }
        if (index < others.Length) { System.Array.Copy(all, index + 1, others, index, others.Length - index); }
        _siblings = others;
    }

    private void Start()
    {
        Initialize();
        ApplyState();
    }

    private void OnEnable()
    {
        Initialize();
        ApplyState(); // 再有効化時に同期状態から復元（装着中なら OnBoneAttach を再送）
    }

    private void OnDisable()
    {
        // 非アクティブ中は同期に参加できないため同期変数は触らず、ローカル表示のみ未装着へ戻す
        if (_appliedPlayerId >= 0)
        {
            _appliedPlayerId = NO_PLAYER;
            if (resetOnDetach) { ResetTransform(); }
            DispatchDetach();
        }
        _playerCache = null;
    }

    // ------------------------------------------------------------------ 装着 / 解除 API

    /// <summary>ローカルプレイヤーを defaultBone・defaultChannel で装着（SendCustomEvent 可）</summary>
    public void AttachLocalPlayer()
    {
        Initialize();
        if (_localPlayer == null) { return; }
        AttachToBone(_localPlayer.playerId, defaultBone);
    }

    /// <summary>指定プレイヤーを defaultBone・defaultChannel で装着</summary>
    public bool Attach(int playerId)
    {
        return AttachToBone(playerId, defaultBone);
    }

    /// <summary>requestedPlayerId / requestedBone / requestedChannel で装着（SendCustomEvent 可）</summary>
    public void AttachRequested()
    {
        AttachToBoneOnChannel(requestedPlayerId, requestedBone, requestedChannel);
    }

    /// <summary>指定プレイヤーの指定ボーンに defaultChannel で装着</summary>
    public bool AttachToBone(int playerId, HumanBodyBones bone)
    {
        return AttachToBoneOnChannel(playerId, bone, defaultChannel);
    }

    /// <summary>
    /// 指定プレイヤーの指定ボーンに装着元 ID（channel）付きで装着し、呼び出し元クライアントをオーナーにして同期する。
    /// 他プレイヤーが装着中の場合は allowReplace が OFF なら無視して false を返す。
    /// </summary>
    public bool AttachToBoneOnChannel(int playerId, HumanBodyBones bone, int attachChannel)
    {
        Initialize();
        if (_localPlayer == null) { return false; }
        VRCPlayerApi player = VRCPlayerApi.GetPlayerById(playerId);
        if (player == null || !player.IsValid()) { return false; }
        if (_syncPlayerId >= 0 && _syncPlayerId != playerId && !allowReplace) { return false; }

        Networking.SetOwner(_localPlayer, gameObject);
        _syncPlayerId = playerId;
        _syncBone = (byte)(int)bone;
        _syncChannel = attachChannel;
        CaptureOffsets(player, bone);
        ApplyState();
        RequestSerialization();
        return true;
    }

    /// <summary>対象に関わらず解除（救助用、SendCustomEvent 可）</summary>
    public void Detach()
    {
        Initialize();
        if (_localPlayer == null) { return; }
        if (_syncPlayerId < 0) { return; }
        Networking.SetOwner(_localPlayer, gameObject);
        _syncPlayerId = NO_PLAYER;
        ApplyState();
        RequestSerialization();
    }

    /// <summary>対象がローカルプレイヤー本人のときのみ解除（自力脱出用、SendCustomEvent 可）</summary>
    public void DetachSelf()
    {
        Initialize();
        if (_localPlayer == null) { return; }
        if (_syncPlayerId != _localPlayer.playerId) { return; }
        Detach();
    }

    /// <summary>未装着ならローカルプレイヤーを装着、装着中なら解除（SendCustomEvent 可）</summary>
    public void Toggle()
    {
        if (_syncPlayerId < 0) { AttachLocalPlayer(); }
        else { Detach(); }
    }

    /// <summary>対象ボーンを変更。装着中なら captureOffsetOnAttach に従いオフセット再計算後に再同期し、未装着なら defaultBone を更新</summary>
    public void SetTargetBone(HumanBodyBones bone)
    {
        Initialize();
        if (_syncPlayerId < 0 || _localPlayer == null)
        {
            defaultBone = bone;
            return;
        }
        VRCPlayerApi player = GetTargetPlayer();
        Networking.SetOwner(_localPlayer, gameObject);
        _syncBone = (byte)(int)bone;
        if (player != null) { CaptureOffsets(player, bone); }
        ApplyState();
        RequestSerialization();
    }

    /// <summary>requestedBone へボーンを変更（SendCustomEvent 可）</summary>
    public void SetBoneRequested()
    {
        SetTargetBone(requestedBone);
    }

    /// <summary>固定オフセットを更新。装着中なら同期用オフセットも更新して再同期（追従への反映は次回の PostLateUpdate）</summary>
    public void SetOffset(Vector3 position, Vector3 eulerRotation)
    {
        Initialize();
        positionOffset = position;
        rotationOffset = eulerRotation;
        if (_syncPlayerId < 0 || _localPlayer == null) { return; }
        Networking.SetOwner(_localPlayer, gameObject);
        _syncPosOffset = position;
        _syncRotOffset = Quaternion.Euler(eulerRotation);
        RequestSerialization();
    }

    /// <summary>ネットワーク経由の装着依頼（オーナー宛て送信で先着順を保証）</summary>
    [NetworkCallable]
    public void RequestAttach(int playerId, int bone, int attachChannel)
    {
        AttachToBoneOnChannel(playerId, (HumanBodyBones)bone, attachChannel);
    }

    /// <summary>ネットワーク経由の解除依頼</summary>
    [NetworkCallable]
    public void RequestDetach()
    {
        Detach();
    }

    // ------------------------------------------------------------------ 状態問い合わせ

    public bool IsAttached()
    {
        return targetPlayerId >= 0 && GetTargetPlayer() != null;
    }

    public bool IsAttachedTo(int playerId)
    {
        return playerId >= 0 && targetPlayerId == playerId;
    }

    /// <summary>装着中かつ指定 channel に一致すれば true（CHANNEL_ANY なら装着中で true）</summary>
    public bool IsAttachedOnChannel(int filterChannel)
    {
        return targetPlayerId >= 0 && (filterChannel == CHANNEL_ANY || channel == filterChannel);
    }

    public bool IsLocalPlayerAttached()
    {
        Initialize();
        return _localPlayer != null && targetPlayerId >= 0 && targetPlayerId == _localPlayer.playerId;
    }

    /// <summary>装着中のプレイヤーを返す（未装着・退室済みなら null）</summary>
    public VRCPlayerApi GetTargetPlayer()
    {
        if (targetPlayerId < 0) { return null; }
        if (_playerCache != null && _playerCache.IsValid() && _playerCache.playerId == targetPlayerId)
        {
            return _playerCache;
        }
        _playerCache = VRCPlayerApi.GetPlayerById(targetPlayerId);
        if (_playerCache == null || !_playerCache.IsValid()) { _playerCache = null; }
        return _playerCache;
    }

    // ------------------------------------------------------------------ 同期

    public override void OnDeserialization()
    {
        Initialize();
        ApplyState();
    }

    /// <summary>
    /// 同期フィールドから状態ミラー・追従・イベントを一括導出する（逆シリアライズ順依存を避けるため FieldChangeCallback を使わず集約）。
    /// 同一プレイヤーで channel のみ変わった場合も解除 → 装着の順に発火し、channel で絞る受信側が追従し直せるようにする。
    /// </summary>
    private void ApplyState()
    {
        targetPlayerId = _syncPlayerId;
        targetBone = (HumanBodyBones)(int)_syncBone;
        channel = _syncChannel;
        if (targetPlayerId == _appliedPlayerId && (targetPlayerId < 0 || channel == _appliedChannel)) { return; }

        int previous = _appliedPlayerId;
        _appliedPlayerId = targetPlayerId;
        _appliedChannel = channel;
        _playerCache = null;

        if (previous >= 0) { DispatchDetach(); }
        if (targetPlayerId >= 0)
        {
            VRCPlayerApi player = GetTargetPlayer();
            if (player != null) { Follow(player); } // 同フレーム内で姿勢を合わせ、1 フレームの飛びを防止
            DispatchAttach();
        }
        else if (resetOnDetach)
        {
            ResetTransform();
        }
    }

    public override void OnPlayerLeft(VRCPlayerApi player)
    {
        if (player == null || player.playerId != _syncPlayerId) { return; }
        // 全クライアントでローカル表示を先に解除（非オーナーの書き込みは次の受信で同じ NO_PLAYER に上書きされるため無害）
        _syncPlayerId = NO_PLAYER;
        ApplyState();
        if (Networking.IsOwner(gameObject)) { RequestSerialization(); }
        // オーナー自身が退室した場合は OnOwnershipTransferred で新オーナーが再送
    }

    public override void OnOwnershipTransferred(VRCPlayerApi player)
    {
        if (player == null || !player.isLocal) { return; }
        // 新オーナー就任時: 対象が退室済みなら掃除し、現在の状態を再送して全クライアントを収束させる
        if (_syncPlayerId >= 0)
        {
            VRCPlayerApi target = VRCPlayerApi.GetPlayerById(_syncPlayerId);
            if (target == null || !target.IsValid())
            {
                _syncPlayerId = NO_PLAYER;
                ApplyState();
            }
        }
        RequestSerialization();
    }

    public override void OnPlayerRespawn(VRCPlayerApi player)
    {
        if (!detachOnRespawn || player == null) { return; }
        // OnPlayerRespawn の発火範囲に依存しないよう、対象本人のクライアントのみ解除を実行
        if (!player.isLocal || player.playerId != _syncPlayerId) { return; }
        Detach();
    }

    // ------------------------------------------------------------------ 追従

    public override void PostLateUpdate()
    {
        if (targetPlayerId < 0) { return; }
        VRCPlayerApi player = GetTargetPlayer();
        if (player == null)
        {
            // 対象未解決時: オーナーなら掃除して同期。非オーナーは遅入室直後のロード待ちの可能性があるため待機
            if (Networking.IsOwner(gameObject) && _syncPlayerId >= 0)
            {
                _syncPlayerId = NO_PLAYER;
                ApplyState();
                RequestSerialization();
            }
            return;
        }
        Follow(player);
    }

    private void Follow(VRCPlayerApi player)
    {
        if (!followPosition && !followRotation && !followScale) { return; }
        HumanBodyBones bone = (HumanBodyBones)(int)_syncBone;
        Vector3 bonePosition;
        Quaternion boneRotation;
        if (!TryGetBonePose(player, bone, out bonePosition, out boneRotation)) { return; } // ボーン未取得時は前フレーム姿勢を維持

        if (followPosition) { transform.position = bonePosition + boneRotation * _syncPosOffset; }
        if (followRotation) { transform.rotation = boneRotation * _syncRotOffset; }
        if (followScale)
        {
            float heightScale = GetAvatarHeightScale(player, referenceEyeHeight);
            transform.localScale = Vector3.Scale(Vector3.one * heightScale, scaleMultiplier);
        }
    }

    private void CaptureOffsets(VRCPlayerApi player, HumanBodyBones bone)
    {
        Vector3 bonePosition;
        Quaternion boneRotation;
        if (captureOffsetOnAttach && TryGetBonePose(player, bone, out bonePosition, out boneRotation))
        {
            _syncPosOffset = Quaternion.Inverse(boneRotation) * (transform.position - bonePosition);
            _syncRotOffset = Quaternion.Inverse(boneRotation) * transform.rotation;
        }
        else
        {
            _syncPosOffset = positionOffset;
            _syncRotOffset = Quaternion.Euler(rotationOffset);
        }
    }

    private void ResetTransform()
    {
        transform.localPosition = _initialLocalPosition;
        transform.localRotation = _initialLocalRotation;
        transform.localScale = _initialLocalScale;
    }

    // ------------------------------------------------------------------ イベント発火

    private void DispatchAttach()
    {
        SendToReceivers(attachEventName);
        if (notifySiblings) { SendToSiblings(EVENT_ATTACH); }
    }

    private void DispatchDetach()
    {
        SendToReceivers(detachEventName);
        if (notifySiblings) { SendToSiblings(EVENT_DETACH); }
    }

    private void SendToReceivers(string eventName)
    {
        if (receivers == null || eventName == null || eventName.Length == 0) { return; }
        bool networked = networkEventTarget != NetworkEventTarget.Self;
        // ApplyState は全クライアントで実行されるため、ネットワーク送信はオーナーのみに限定して二重配信を防止
        if (networked && !Networking.IsOwner(gameObject)) { return; }
        for (int i = 0; i < receivers.Length; i++)
        {
            UdonBehaviour receiver = receivers[i];
            if (receiver == null) { continue; }
            if (networked) { receiver.SendCustomNetworkEvent(networkEventTarget, eventName); }
            else { receiver.SendCustomEvent(eventName); }
        }
    }

    private void SendToSiblings(string eventName)
    {
        for (int i = 0; i < _siblings.Length; i++)
        {
            if (_siblings[i] == null) { continue; }
            _siblings[i].SendCustomEvent(eventName);
        }
    }

    // ------------------------------------------------------------------ 共通ヘルパ(追従器からも使う)

    /// <summary>ボーンの位置・回転を取得。アバターに無いボーンや未ロード時は false</summary>
    public static bool TryGetBonePose(VRCPlayerApi player, HumanBodyBones bone, out Vector3 position, out Quaternion rotation)
    {
        position = Vector3.zero;
        rotation = Quaternion.identity;
        if (player == null || !player.IsValid()) { return false; }
        position = player.GetBonePosition(bone);
        if (position == Vector3.zero) { return false; }
        rotation = player.GetBoneRotation(bone);
        return true;
    }

    /// <summary>
    /// Humanoid 階層で一つ上の親ボーンを返す（Hips・LastBone・範囲外は Hips）。
    /// 省略可能ボーン（UpperChest・Chest・Neck・Shoulder・指・つま先・目・顎）の代替探索に使用。
    /// </summary>
    public static HumanBodyBones ParentBone(HumanBodyBones bone)
    {
        // Udon は enum 配列を生成できないため switch で定義（enum 比較ではなく int 変換で分岐）
        switch ((int)bone)
        {
            case (int)HumanBodyBones.Spine: return HumanBodyBones.Hips;
            case (int)HumanBodyBones.Chest: return HumanBodyBones.Spine;
            case (int)HumanBodyBones.UpperChest: return HumanBodyBones.Chest;
            case (int)HumanBodyBones.Neck: return HumanBodyBones.UpperChest;
            case (int)HumanBodyBones.Head: return HumanBodyBones.Neck;
            case (int)HumanBodyBones.LeftEye: return HumanBodyBones.Head;
            case (int)HumanBodyBones.RightEye: return HumanBodyBones.Head;
            case (int)HumanBodyBones.Jaw: return HumanBodyBones.Head;

            case (int)HumanBodyBones.LeftShoulder: return HumanBodyBones.UpperChest;
            case (int)HumanBodyBones.LeftUpperArm: return HumanBodyBones.LeftShoulder;
            case (int)HumanBodyBones.LeftLowerArm: return HumanBodyBones.LeftUpperArm;
            case (int)HumanBodyBones.LeftHand: return HumanBodyBones.LeftLowerArm;
            case (int)HumanBodyBones.RightShoulder: return HumanBodyBones.UpperChest;
            case (int)HumanBodyBones.RightUpperArm: return HumanBodyBones.RightShoulder;
            case (int)HumanBodyBones.RightLowerArm: return HumanBodyBones.RightUpperArm;
            case (int)HumanBodyBones.RightHand: return HumanBodyBones.RightLowerArm;

            case (int)HumanBodyBones.LeftUpperLeg: return HumanBodyBones.Hips;
            case (int)HumanBodyBones.LeftLowerLeg: return HumanBodyBones.LeftUpperLeg;
            case (int)HumanBodyBones.LeftFoot: return HumanBodyBones.LeftLowerLeg;
            case (int)HumanBodyBones.LeftToes: return HumanBodyBones.LeftFoot;
            case (int)HumanBodyBones.RightUpperLeg: return HumanBodyBones.Hips;
            case (int)HumanBodyBones.RightLowerLeg: return HumanBodyBones.RightUpperLeg;
            case (int)HumanBodyBones.RightFoot: return HumanBodyBones.RightLowerLeg;
            case (int)HumanBodyBones.RightToes: return HumanBodyBones.RightFoot;

            case (int)HumanBodyBones.LeftThumbProximal: return HumanBodyBones.LeftHand;
            case (int)HumanBodyBones.LeftThumbIntermediate: return HumanBodyBones.LeftThumbProximal;
            case (int)HumanBodyBones.LeftThumbDistal: return HumanBodyBones.LeftThumbIntermediate;
            case (int)HumanBodyBones.LeftIndexProximal: return HumanBodyBones.LeftHand;
            case (int)HumanBodyBones.LeftIndexIntermediate: return HumanBodyBones.LeftIndexProximal;
            case (int)HumanBodyBones.LeftIndexDistal: return HumanBodyBones.LeftIndexIntermediate;
            case (int)HumanBodyBones.LeftMiddleProximal: return HumanBodyBones.LeftHand;
            case (int)HumanBodyBones.LeftMiddleIntermediate: return HumanBodyBones.LeftMiddleProximal;
            case (int)HumanBodyBones.LeftMiddleDistal: return HumanBodyBones.LeftMiddleIntermediate;
            case (int)HumanBodyBones.LeftRingProximal: return HumanBodyBones.LeftHand;
            case (int)HumanBodyBones.LeftRingIntermediate: return HumanBodyBones.LeftRingProximal;
            case (int)HumanBodyBones.LeftRingDistal: return HumanBodyBones.LeftRingIntermediate;
            case (int)HumanBodyBones.LeftLittleProximal: return HumanBodyBones.LeftHand;
            case (int)HumanBodyBones.LeftLittleIntermediate: return HumanBodyBones.LeftLittleProximal;
            case (int)HumanBodyBones.LeftLittleDistal: return HumanBodyBones.LeftLittleIntermediate;

            case (int)HumanBodyBones.RightThumbProximal: return HumanBodyBones.RightHand;
            case (int)HumanBodyBones.RightThumbIntermediate: return HumanBodyBones.RightThumbProximal;
            case (int)HumanBodyBones.RightThumbDistal: return HumanBodyBones.RightThumbIntermediate;
            case (int)HumanBodyBones.RightIndexProximal: return HumanBodyBones.RightHand;
            case (int)HumanBodyBones.RightIndexIntermediate: return HumanBodyBones.RightIndexProximal;
            case (int)HumanBodyBones.RightIndexDistal: return HumanBodyBones.RightIndexIntermediate;
            case (int)HumanBodyBones.RightMiddleProximal: return HumanBodyBones.RightHand;
            case (int)HumanBodyBones.RightMiddleIntermediate: return HumanBodyBones.RightMiddleProximal;
            case (int)HumanBodyBones.RightMiddleDistal: return HumanBodyBones.RightMiddleIntermediate;
            case (int)HumanBodyBones.RightRingProximal: return HumanBodyBones.RightHand;
            case (int)HumanBodyBones.RightRingIntermediate: return HumanBodyBones.RightRingProximal;
            case (int)HumanBodyBones.RightRingDistal: return HumanBodyBones.RightRingIntermediate;
            case (int)HumanBodyBones.RightLittleProximal: return HumanBodyBones.RightHand;
            case (int)HumanBodyBones.RightLittleIntermediate: return HumanBodyBones.RightLittleProximal;
            case (int)HumanBodyBones.RightLittleDistal: return HumanBodyBones.RightLittleIntermediate;

            // Hips（終点）、LastBone、範囲外
            default: return HumanBodyBones.Hips;
        }
    }

    /// <summary>
    /// bone の位置・回転を取得し、無ければ親へさかのぼって最初に取れたボーンを resolvedBone に返す。
    /// Hips でも取れない場合は false（resolvedBone は bone のまま、position / rotation は初期値）。
    /// オフセット基準には bone ではなく resolvedBone を使用し、全体一致が必要なら解決済みボーンを同期すること。
    /// LastBone や範囲外の値は Hips から開始する。
    /// </summary>
    public static bool TryGetBonePoseOrParent(VRCPlayerApi player, HumanBodyBones bone, out Vector3 position, out Quaternion rotation, out HumanBodyBones resolvedBone)
    {
        position = Vector3.zero;
        rotation = Quaternion.identity;
        resolvedBone = bone;
        if (player == null || !player.IsValid()) { return false; }
        // LastBone や範囲外の値は GetBonePosition で例外になり得るため Hips から開始
        int index = (int)bone;
        HumanBodyBones current = index >= 0 && index < (int)HumanBodyBones.LastBone ? bone : HumanBodyBones.Hips;
        // 最深部の指先でも自身を含め 11 ボーン（親を 10 回たどる）で Hips に到達するため、安全上限 12 回で必ず停止
        for (int i = 0; i < 12; i++)
        {
            if (TryGetBonePose(player, current, out position, out rotation))
            {
                resolvedBone = current;
                return true;
            }
            if (current == HumanBodyBones.Hips) { break; }
            current = ParentBone(current);
        }
        position = Vector3.zero;
        rotation = Quaternion.identity;
        return false;
    }

    /// <summary>アバターの目線高さを基準とした倍率（referenceEyeHeight のとき 1）</summary>
    public static float GetAvatarHeightScale(VRCPlayerApi player, float referenceEyeHeight)
    {
        if (player == null || !player.IsValid()) { return 1f; }
        float reference = Mathf.Max(referenceEyeHeight, 0.01f);
        return player.GetAvatarEyeHeightAsMeters() / reference;
    }

    /// <summary>主要 19 ボーンのうち point に最も近いボーンを返す（未取得ボーンは無視、見つからなければ Hips）</summary>
    public static HumanBodyBones FindClosestBone(VRCPlayerApi player, Vector3 point)
    {
        // Udon は new HumanBodyBones[] を生成できないため int 配列で保持
        int[] candidates = new int[]
        {
            (int)HumanBodyBones.Hips, (int)HumanBodyBones.Spine, (int)HumanBodyBones.Chest, (int)HumanBodyBones.Neck, (int)HumanBodyBones.Head,
            (int)HumanBodyBones.LeftShoulder, (int)HumanBodyBones.LeftUpperArm, (int)HumanBodyBones.LeftLowerArm, (int)HumanBodyBones.LeftHand,
            (int)HumanBodyBones.RightShoulder, (int)HumanBodyBones.RightUpperArm, (int)HumanBodyBones.RightLowerArm, (int)HumanBodyBones.RightHand,
            (int)HumanBodyBones.LeftUpperLeg, (int)HumanBodyBones.LeftLowerLeg, (int)HumanBodyBones.LeftFoot,
            (int)HumanBodyBones.RightUpperLeg, (int)HumanBodyBones.RightLowerLeg, (int)HumanBodyBones.RightFoot,
        };
        HumanBodyBones best = HumanBodyBones.Hips;
        float bestSqr = float.MaxValue;
        if (player == null || !player.IsValid()) { return best; }
        for (int i = 0; i < candidates.Length; i++)
        {
            HumanBodyBones bone = (HumanBodyBones)candidates[i];
            Vector3 bonePosition = player.GetBonePosition(bone);
            if (bonePosition == Vector3.zero) { continue; }
            float sqr = Vector3.SqrMagnitude(bonePosition - point);
            if (sqr < bestSqr)
            {
                bestSqr = sqr;
                best = bone;
            }
        }
        return best;
    }
}
