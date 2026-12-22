using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

/// <summary>
/// RestraintCore に装着されたプレイヤーのボーンへこの GameObject を追従させる（VRC Position Constraint のプレイヤー版）。
/// Core の OnBoneAttach / OnBoneDetach と毎フレームの状態確認で追従を開始／停止し、useCoreBone に応じて追従ボーンを選ぶ。
/// </summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class PlayerBoneConstraint : UdonSharpBehaviour
{
    [Header("コア")]
    [Tooltip("装着状態を持つ RestraintCore。未設定なら同じ GameObject → 親 の順で探す")]
    public RestraintCore core;

    [Tooltip("ON なら Core が装着したボーンに追従する。OFF なら下の targetBone に追従する")]
    public bool useCoreBone = false;

    [Tooltip("反応する装着元ID(channel)。-1 ならどの装着元にも反応する。複数ギミックで Core を共有するとき、自分のギミックの装着だけに反応させる")]
    public int channel = RestraintCore.CHANNEL_ANY;

    [Header("ターゲット設定")]
    [Tooltip("追従するボーン(useCoreBone=OFF のとき)")]
    public HumanBodyBones targetBone = HumanBodyBones.Hips;

    [Header("追従設定")]
    [Tooltip("追従の強さ(0-1)。1 で即座に一致。装着直後の 1 フレームは必ず 1 でスナップする")]
    public float followStrength = 1f;

    [Header("位置追従設定")]
    [Tooltip("位置を追従するか")]
    public bool followPosition = true;

    [Tooltip("位置オフセット(ボーン座標系)")]
    public Vector3 positionOffset = Vector3.zero;

    [Header("回転追従設定")]
    [Tooltip("回転を追従するか")]
    public bool followRotation = false;

    [Tooltip("回転オフセット(Euler角)")]
    public Vector3 rotationOffset = Vector3.zero;

    [Header("スケール追従設定")]
    [Tooltip("スケールを追従するか")]
    public bool followScale = false;

    [Tooltip("スケールオフセット(身長倍率に掛ける)")]
    public Vector3 scaleOffset = Vector3.one;

    [Tooltip("この目線の高さ(m)のとき scaleOffset が等倍で適用される")]
    public float referenceEyeHeight = 2f;

    [Header("解除")]
    [Tooltip("解除時に初期の位置・回転・スケール(ローカル)へ戻すか")]
    public bool resetOnDetach = true;

    /// <summary>追従中のプレイヤー ID（Core の読み取り専用ミラー、-1 = 未追従）</summary>
    [HideInInspector] public int targetPlayerId = -1;

    protected Vector3 initialLocalPosition;
    protected Quaternion initialLocalRotation;
    protected Vector3 initialLocalScale;
    protected VRCPlayerApi playerCache;
    /// <summary>装着直後の初回スナップ待ちフラグ（有効なボーン姿勢が取れるまで待機し、初回のみ強さ 1 で追従）</summary>
    protected bool snapPending;
    // ボーン姿勢が未取得（ロード中等）なら立て、初回スナップを次フレームへ持ち越す
    protected bool poseMissed;

    private bool _initialized = false;
    private bool _following = false;

    // ------------------------------------------------------------------ ライフサイクル

    protected void Initialize()
    {
        if (_initialized) { return; }
        _initialized = true;
        initialLocalPosition = transform.localPosition;
        initialLocalRotation = transform.localRotation;
        initialLocalScale = transform.localScale;
        if (core == null) { core = GetComponent<RestraintCore>(); }
        if (core == null) { core = GetComponentInParent<RestraintCore>(); }
    }

    protected void Start()
    {
        Initialize();
        Resync();
    }

    protected void OnEnable()
    {
        Initialize();
        Resync(); // 非アクティブ中のイベント取りこぼしを補完
    }

    protected void OnDisable()
    {
        // 追従中に非アクティブ化された場合のみ初期姿勢へ戻す（再有効化時は Resync で再開）
        if (_following && resetOnDetach) { ResetTransform(); }
        _following = false;
        targetPlayerId = -1;
        playerCache = null;
    }

    // ------------------------------------------------------------------ Core イベント

    /// <summary>RestraintCore からの装着通知</summary>
    public void OnBoneAttach()
    {
        Initialize();
        Resync();
    }

    /// <summary>RestraintCore からの解除通知</summary>
    public void OnBoneDetach()
    {
        Initialize();
        Resync();
    }

    /// <summary>Core の状態と channel の一致を読み直し、追従の開始・停止を切り替える</summary>
    public void Resync()
    {
        int id = (core != null && core.IsAttachedOnChannel(channel)) ? core.targetPlayerId : -1;
        if (id >= 0)
        {
            if (!_following || targetPlayerId != id)
            {
                _following = true;
                targetPlayerId = id;
                playerCache = null;
                snapPending = true;
                OnFollowStarted();
            }
        }
        else if (_following)
        {
            _following = false;
            targetPlayerId = -1;
            playerCache = null;
            if (resetOnDetach) { ResetTransform(); }
            OnFollowStopped();
        }
    }

    /// <summary>追従開始時フック（派生クラス用）</summary>
    protected virtual void OnFollowStarted() { }

    /// <summary>追従停止時フック（派生クラス用）</summary>
    protected virtual void OnFollowStopped() { }

    // ------------------------------------------------------------------ 追従

    public override void PostLateUpdate()
    {
        if (core == null) { return; }
        int coreId = core.IsAttachedOnChannel(channel) ? core.targetPlayerId : -1;
        if (coreId != targetPlayerId) { Resync(); } // 配線漏れ・取りこぼし・channel 変化時のフォールバック
        if (!_following) { return; }
        VRCPlayerApi player = ResolvePlayer();
        if (player == null) { return; }
        poseMissed = false;
        UpdateConstraint(player);
        if (!poseMissed) { snapPending = false; }
    }

    /// <summary>毎フレームの追従更新（派生クラスで差し替え／拡張）</summary>
    protected virtual void UpdateConstraint(VRCPlayerApi targetPlayer)
    {
        SetConstraint(targetPlayer);
    }

    /// <summary>位置・回転・スケールの標準追従を適用</summary>
    protected void SetConstraint(VRCPlayerApi targetPlayer)
    {
        Vector3 bonePosition;
        Quaternion boneRotation;
        if (!RestraintCore.TryGetBonePose(targetPlayer, ResolveBone(), out bonePosition, out boneRotation)) { poseMissed = true; return; }
        float strength = snapPending ? 1f : followStrength;

        if (followPosition)
        {
            Vector3 targetPosition = bonePosition + boneRotation * positionOffset;
            transform.position = Vector3.Lerp(transform.position, targetPosition, strength);
        }
        if (followRotation)
        {
            Quaternion targetRotation = boneRotation * Quaternion.Euler(rotationOffset);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, strength);
        }
        if (followScale)
        {
            float heightScale = RestraintCore.GetAvatarHeightScale(targetPlayer, referenceEyeHeight);
            Vector3 targetScale = Vector3.Scale(Vector3.one * heightScale, scaleOffset);
            transform.localScale = Vector3.Lerp(transform.localScale, targetScale, strength);
        }
    }

    /// <summary>実際に追従対象とするボーンを返す</summary>
    protected HumanBodyBones ResolveBone()
    {
        return (useCoreBone && core != null) ? core.targetBone : targetBone;
    }

    protected VRCPlayerApi ResolvePlayer()
    {
        if (targetPlayerId < 0) { return null; }
        if (playerCache != null && playerCache.IsValid() && playerCache.playerId == targetPlayerId) { return playerCache; }
        playerCache = VRCPlayerApi.GetPlayerById(targetPlayerId);
        if (playerCache == null || !playerCache.IsValid()) { playerCache = null; }
        return playerCache;
    }

    protected void ResetTransform()
    {
        transform.localPosition = initialLocalPosition;
        transform.localRotation = initialLocalRotation;
        transform.localScale = initialLocalScale;
    }

    // ------------------------------------------------------------------ 状態問い合わせ

    /// <summary>追従中かつ対象プレイヤーが在室していれば true</summary>
    public bool IsAttached()
    {
        return _following && ResolvePlayer() != null;
    }
}
