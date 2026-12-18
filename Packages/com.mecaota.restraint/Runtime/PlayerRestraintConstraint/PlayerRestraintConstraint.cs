using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

/// <summary>
/// RestraintCore に装着されたプレイヤーがローカルプレイヤー（自分）のとき、SetVelocity で自分をこの位置へ拘束する。
/// 処理は本人クライアントのみで動作し、他者には VRChat 標準の位置同期で共有される。
/// 解除（Respawn / 退室 / Detach）は Core 側が担う。
/// </summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class PlayerRestraintConstraint : UdonSharpBehaviour
{
    [Header("コア")]
    [Tooltip("装着状態を持つ RestraintCore。未設定なら同じ GameObject → 親 の順で探す")]
    public RestraintCore core;

    [Tooltip("反応する装着元ID(channel)。-1 ならどの装着元にも反応する")]
    public int channel = RestraintCore.CHANNEL_ANY;

    [Header("ターゲット設定")]
    [Tooltip("拘束の基準にするプレイヤーのボーン(このボーンがオブジェクト位置に来る)")]
    public HumanBodyBones targetBone = HumanBodyBones.Hips;

    [Header("拘束設定")]
    [Tooltip("拘束の強さ(0-1)。差分/dt に掛ける")]
    public float followStrength = 1f;

    [Tooltip("拘束位置のオフセット(ワールド座標)")]
    public Vector3 positionOffset = Vector3.zero;

    [Tooltip("装着直後の最初の更新でオブジェクト(アンカー)をプレイヤーのボーン位置へ動かすか。OFF ならアンカーは固定でプレイヤーをそこへ引き寄せる(決まった場所に留める用途)。ON は「現在地で拘束を始める」用途")]
    public bool snapToPlayerOnAttach = false;

    [Header("軸無視設定")]
    [Tooltip("X軸を無視するか")]
    public bool ignoreX = false;

    [Tooltip("Y軸を無視するか")]
    public bool ignoreY = false;

    [Tooltip("Z軸を無視するか")]
    public bool ignoreZ = false;

    [Header("解除")]
    [Tooltip("解除時に初期の位置(ローカル)へ戻すか")]
    public bool resetOnDetach = true;

    /// <summary>Core が装着しているプレイヤー ID（-1 = 未装着、他人の場合も格納）。読み取り専用</summary>
    [HideInInspector] public int targetPlayerId = -1;

    /// <summary>外部スクリプトから毎フレーム書き込む動的オフセット（ワールド座標）。解除時に 0 へ戻る</summary>
    [HideInInspector] public Vector3 dynamicOffset = Vector3.zero;

    private VRCPlayerApi _localPlayer;
    private Vector3 _initialLocalPosition;
    private bool _initialized = false;
    private bool _active = false;      // ローカルプレイヤーを拘束駆動中
    private bool _firstUpdate = false;

    // ------------------------------------------------------------------ ライフサイクル

    private void Initialize()
    {
        if (_initialized) { return; }
        _initialized = true;
        _localPlayer = Networking.LocalPlayer;
        _initialLocalPosition = transform.localPosition;
        if (core == null) { core = GetComponent<RestraintCore>(); }
        if (core == null) { core = GetComponentInParent<RestraintCore>(); }
    }

    private void Start()
    {
        Initialize();
        Resync();
    }

    private void OnEnable()
    {
        Initialize();
        Resync();
    }

    private void OnDisable()
    {
        if (_active && resetOnDetach) { transform.localPosition = _initialLocalPosition; }
        _active = false;
        targetPlayerId = -1;
        dynamicOffset = Vector3.zero;
    }

    // ------------------------------------------------------------------ Core イベント

    public void OnBoneAttach()
    {
        Initialize();
        Resync();
    }

    public void OnBoneDetach()
    {
        Initialize();
        Resync();
    }

    /// <summary>Core の状態と channel の一致を読み直し、対象が自分なら拘束開始、そうでなければ停止</summary>
    public void Resync()
    {
        int id = (core != null && core.IsAttachedOnChannel(channel)) ? core.targetPlayerId : -1;
        targetPlayerId = id;
        bool shouldDrive = id >= 0 && _localPlayer != null && id == _localPlayer.playerId;
        if (shouldDrive && !_active)
        {
            _active = true;
            _firstUpdate = snapToPlayerOnAttach;
        }
        else if (!shouldDrive && _active)
        {
            _active = false;
            _firstUpdate = false;
            dynamicOffset = Vector3.zero;
            if (resetOnDetach) { transform.localPosition = _initialLocalPosition; }
        }
    }

    // ------------------------------------------------------------------ 拘束

    private void Update()
    {
        if (core == null) { return; }
        int coreId = core.IsAttachedOnChannel(channel) ? core.targetPlayerId : -1;
        if (coreId != targetPlayerId) { Resync(); } // イベント取りこぼし・channel 変化時のフォールバック
        if (!_active) { return; }
        if (_localPlayer == null || !_localPlayer.IsValid()) { return; }

        Vector3 bonePosition;
        Quaternion boneRotation;
        if (!RestraintCore.TryGetBonePose(_localPlayer, targetBone, out bonePosition, out boneRotation)) { return; }

        if (_firstUpdate)
        {
            // 初回は現在地で拘束を開始（アンカーをプレイヤーボーンへ移動）
            transform.position = bonePosition;
            _firstUpdate = false;
            return;
        }
        RestrainPlayer(_localPlayer, bonePosition);
    }

    private void RestrainPlayer(VRCPlayerApi player, Vector3 bonePosition)
    {
        Vector3 restraintPosition = transform.position + positionOffset + dynamicOffset;
        // 接地中は拘束位置の Y をボーン Y 以上に保ち、地面へのめり込みを防止
        if (player.IsPlayerGrounded()) { restraintPosition.y = Mathf.Max(restraintPosition.y, bonePosition.y); }

        Vector3 diff = restraintPosition - bonePosition;
        if (ignoreX) { diff.x = 0f; }
        if (ignoreY) { diff.y = 0f; }
        if (ignoreZ) { diff.z = 0f; }

        float deltaTime = Time.deltaTime;
        if (deltaTime <= 0f) { return; }
        player.SetVelocity(diff / deltaTime * followStrength);
    }

    // ------------------------------------------------------------------ 状態問い合わせ

    /// <summary>ローカルプレイヤーをこの拘束で現在駆動中なら true</summary>
    public bool IsAttached()
    {
        return _active;
    }
}
