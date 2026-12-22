using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

/// <summary>
/// 2 本のボーン（始点: ResolveBone()、終点: toBone）の間に位置・向き・長さと太さを合わせる追従器。
/// Y 軸を始点→終点に揃える。親の lossyScale が 1 かつ 1 単位メッシュであることが前提。
/// 基底の位置／回転／スケール追従設定と各オフセットは使わない（useCoreBone は始点のみ有効）。
/// </summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class PlayerBonePairConstraint : PlayerBoneConstraint
{
    [Header("ペア追従設定")]
    [Tooltip("終点側のボーン(始点は targetBone)")]
    public HumanBodyBones toBone = HumanBodyBones.Neck;

    [Range(0f, 1f)]
    [Tooltip("from→to の線上の配置位置(0=from、0.5=中点、1=to)")]
    public float along = 0.5f;

    [Tooltip("Y スケールに掛ける倍率(骨の長さ × これ)")]
    public float lengthScale = 1f;

    [Tooltip("X と Z の太さ(アバター身長倍率 × これ)")]
    public float girth = 0.12f;

    protected override void UpdateConstraint(VRCPlayerApi targetPlayer)
    {
        Vector3 from;
        Quaternion fromRot;
        HumanBodyBones resolved;
        if (!RestraintCore.TryGetBonePoseOrParent(targetPlayer, ResolveBone(), out from, out fromRot, out resolved)) { poseMissed = true; return; }

        Vector3 to;
        Quaternion toRot;
        if (!RestraintCore.TryGetBonePoseOrParent(targetPlayer, toBone, out to, out toRot, out resolved)) { poseMissed = true; return; }

        Vector3 delta = to - from;
        float length = delta.magnitude;

        // 距離が極小（同ボーン解決時等）でも位置・向きを始点へ合わせるため、上方向を代用して続行
        Vector3 dir = length < 1e-4f ? fromRot * Vector3.up : delta / length;
        Vector3 hint = fromRot * Vector3.forward;
        if (Mathf.Abs(Vector3.Dot(dir, hint)) > 0.95f)
        {
            hint = fromRot * Vector3.right;
        }
        // LookRotation は +Z を対象に向けるため、X+90° 回転で +Y を dir に一致させる
        Quaternion targetRotation = Quaternion.LookRotation(dir, hint) * Quaternion.Euler(90f, 0f, 0f);

        float strength = snapPending ? 1f : followStrength;
        Vector3 targetPosition = Vector3.Lerp(from, to, along);
        float thickness = RestraintCore.GetAvatarHeightScale(targetPlayer, referenceEyeHeight) * girth;
        Vector3 targetScale = new Vector3(thickness, length * lengthScale, thickness);

        transform.position = Vector3.Lerp(transform.position, targetPosition, strength);
        transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, strength);
        transform.localScale = Vector3.Lerp(transform.localScale, targetScale, strength);
    }
}
