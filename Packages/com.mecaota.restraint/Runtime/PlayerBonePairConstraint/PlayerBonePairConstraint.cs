using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

/// <summary>
/// 2 本のボーンの間に、この GameObject の位置・向き・長さと太さを合わせる追従器。
/// from には基底の targetBone(ResolveBone)、to には toBone を使い、Y 軸を from→to の向きに揃える。
/// 前提: 親の lossyScale が 1 で、表示するメッシュが 1 単位(Cube など)であること。
/// 基底の followPosition / followRotation / followScale と各 offset は使わない。useCoreBone は始点だけに効く。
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

        // 始点と終点が同じボーン等で長さ 0 でも始点に追従させるため、早期 return せず上向きを代用する
        Vector3 dir = length < 1e-4f ? fromRot * Vector3.up : delta / length;
        Vector3 hint = fromRot * Vector3.forward;
        if (Mathf.Abs(Vector3.Dot(dir, hint)) > 0.95f)
        {
            hint = fromRot * Vector3.right;
        }
        // LookRotation は +Z を dir に向けるので、X+90° で +Y を dir に揃える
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
