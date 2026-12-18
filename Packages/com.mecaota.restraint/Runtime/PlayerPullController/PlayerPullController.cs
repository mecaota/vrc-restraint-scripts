using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.SDK3.Rendering;
using VRC.Udon.Common;

/// <summary>
/// cocoons の RestraintCore に装着されたローカルプレイヤーを pullAnchor へ水平に一定速度で引き寄せる。
/// 移動入力に応じて引き寄せ速度を減衰させ、自己移動（moveAllow）も合成できる。
/// SetVelocity の競合を防ぐため exclusiveCores 装着中は停止し、Y 軸速度（重力・ジャンプ）は温存する。
/// </summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class PlayerPullController : UdonSharpBehaviour
{
    [Header("引き寄せ先")]
    [Tooltip("引き寄せる目標（ボーンの子にすればアニメに追従する）")]
    public Transform pullAnchor;

    [Header("捕縛判定")]
    [Tooltip("監視する RestraintCore。どれかに自分の playerId が入っていたら引き寄せを駆動する")]
    public RestraintCore[] cocoons;

    [Tooltip("cocoons の装着元ID(channel)。この channel で装着されたものだけを捕まったとみなす。-1 なら全て")]
    public int channel = RestraintCore.CHANNEL_ANY;

    [Tooltip("ほかの拘束の RestraintCore（同時に SetVelocity すると競合するので、これに自分が入っている間は引き寄せを止める）")]
    public RestraintCore[] exclusiveCores;

    [Tooltip("exclusiveCores の装着元ID(channel)。-1 なら全て")]
    public int exclusiveChannel = RestraintCore.CHANNEL_ANY;

    [Tooltip("捕まったらオフにするオブジェクト（ローカルのみ）。オンには戻さないので、戻すのはほかの仕組みに任せる")]
    public GameObject hideOnPull;

    [Header("引き寄せ")]
    [Tooltip("基本の引き寄せ速度 (m/s)")]
    public float pullSpeed = 2.0f;

    [Tooltip("移動入力に対する引き寄せ減衰 (0..1)。1で全力入力時に minPullSpeed まで下がる")]
    public float resistanceStrength = 1.0f;

    [Tooltip("全力入力時に残る引き寄せ速度 (m/s)。0で「振り切れる」、>0で「遅くなるだけ・必ず引かれる」")]
    public float minPullSpeed = 0.0f;

    [Tooltip("入力方向への自己移動の許容 (0..1)。1で「遅いが自分で移動できる」、0で「移動不可」")]
    public float moveAllow = 1.0f;

    [Tooltip("自己移動の基準速度。0以下なら GetWalkSpeed() を使う")]
    public float moveSpeed = 0f;

    [Tooltip("この距離（水平m）まで近づいたら引き寄せを止める（拘束は残る）")]
    public float arriveDistance = 0.6f;

    [Header("酔い対策")]
    [Tooltip("捕縛直後に引き寄せ速度を立ち上げる時間 (秒)")]
    public float rampUpTime = 0.4f;

    [Tooltip("速度変化の上限 (m/s^2)。急激な引き寄せを抑える")]
    public float maxAccel = 12f;

    [Tooltip("入力の不感帯")]
    public float deadZone = 0.05f;

    private VRCPlayerApi _local;
    private VRCCameraSettings _camera;
    private float _h, _v;      // 移動入力（-1..1、イベント更新）
    private float _ramp;       // 立ち上がり係数（0..1）
    private Vector3 _applied;  // 前フレーム適用速度（加速度制限用）
    private bool _driving;

    void Start()
    {
        _local = Networking.LocalPlayer;
        _camera = VRCCameraSettings.ScreenCamera;
    }

    public override void InputMoveHorizontal(float value, UdonInputEventArgs args)
    {
        _h = (Mathf.Abs(value) >= deadZone) ? value : 0f;
    }

    public override void InputMoveVertical(float value, UdonInputEventArgs args)
    {
        _v = (Mathf.Abs(value) >= deadZone) ? value : 0f;
    }

    void Update()
    {
        if (_local == null || !_local.IsValid()) { return; }
        int myId = _local.playerId;

        // 捕獲時に hideOnPull を非アクティブ化（他システムの表示制御を壊さないよう自動復帰はしない）
        bool captured = IsHeldBy(cocoons, channel, myId);
        if (hideOnPull != null && captured && hideOnPull.activeSelf) { hideOnPull.SetActive(false); }

        // 他拘束との SetVelocity 競合を回避
        if (IsHeldBy(exclusiveCores, exclusiveChannel, myId)) { _driving = false; _ramp = 0f; return; }

        if (!captured) { _driving = false; _ramp = 0f; return; }
        if (pullAnchor == null) { return; }

        Vector3 pos = _local.GetPosition();
        Vector3 to = pullAnchor.position - pos;
        to.y = 0f;
        float dist = to.magnitude;
        // 到達時は駆動のみ停止（Core の拘束状態は維持）
        if (dist <= arriveDistance) { _driving = false; _ramp = 0f; return; }
        Vector3 pullDir = to / dist;

        _ramp = Mathf.MoveTowards(_ramp, 1f, Time.deltaTime / Mathf.Max(rampUpTime, 0.01f));

        // 入力ベクトルをワールド水平方向へ変換（VR はプレイヤー向き、デスクトップはカメラ向き基準）
        float inputMag = Mathf.Clamp01(new Vector2(_h, _v).magnitude);
        Quaternion rot = _local.IsUserInVR() ? _local.GetRotation()
            : (_camera != null ? _camera.Rotation : _local.GetRotation());
        Vector3 inputWorld = rot * new Vector3(_h, 0f, _v);
        inputWorld.y = 0f;
        inputWorld = (inputWorld.sqrMagnitude > 1e-4f) ? inputWorld.normalized : Vector3.zero;

        // 入力量に応じて引き寄せ速度を減衰（下限 minPullSpeed）
        float resist = Mathf.Clamp01(resistanceStrength * inputMag);
        float effPull = Mathf.Lerp(pullSpeed, minPullSpeed, resist) * _ramp;
        Vector3 pullVel = pullDir * effPull;

        float ms = (moveSpeed > 0f) ? moveSpeed : _local.GetWalkSpeed();
        Vector3 moveVel = inputWorld * (ms * moveAllow * inputMag);

        // 水平成分のみ合成し、Y 速度は重力・ジャンプを維持するためそのまま残す
        Vector3 horiz = pullVel + moveVel;
        float keptY = _local.GetVelocity().y;

        // 走っている最中の捕獲でも急停止しないよう、駆動開始時の現在速度から加速度制限で補間
        if (!_driving) { _applied = _local.GetVelocity(); _driving = true; }
        Vector3 desired = new Vector3(horiz.x, keptY, horiz.z);
        _applied = Vector3.MoveTowards(_applied, desired, maxAccel * Time.deltaTime);
        _applied.y = keptY;
        _local.SetVelocity(_applied);
    }

    // 指定配列のいずれかの Core に、指定 channel で playerId が装着されているか判定（targetPlayerId は同期状態のミラー）
    private bool IsHeldBy(RestraintCore[] cores, int filterChannel, int playerId)
    {
        if (cores == null) { return false; }
        for (int i = 0; i < cores.Length; i++)
        {
            var c = cores[i];
            if (c != null && c.targetPlayerId == playerId && c.IsAttachedOnChannel(filterChannel)) { return true; }
        }
        return false;
    }
}
