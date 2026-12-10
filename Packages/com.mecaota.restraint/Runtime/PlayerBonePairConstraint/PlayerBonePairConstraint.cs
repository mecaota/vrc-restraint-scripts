using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

/// <summary>
/// 2 本のボーンの間に、この GameObject の位置・向き・長さと太さを合わせる追従器。
/// from には基底の targetBone(ResolveBone)、to には toBone を使い、Y 軸を from→to の向きに揃える。
/// </summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class PlayerBonePairConstraint : PlayerBoneConstraint
{
    [Header("ペア追従設定")]
    [Tooltip("終点側のボーン(始点は targetBone)")]
    public HumanBodyBones toBone = HumanBodyBones.Neck;

    [Tooltip("from→to の線上の配置位置(0=from、0.5=中点、1=to)")]
    public float along = 0.5f;

    [Tooltip("Y スケールに掛ける倍率(骨の長さ × これ)")]
    public float lengthScale = 1f;

    [Tooltip("X と Z の太さ(アバター身長倍率 × これ)")]
    public float girth = 0.12f;

    protected override void UpdateConstraint(VRCPlayerApi targetPlayer)
    {
        Vector3 from = targetPlayer.GetBonePosition(ResolveBone());
        Vector3 to = targetPlayer.GetBonePosition(toBone);
        if (from == Vector3.zero || to == Vector3.zero) { poseMissed = true; return; }

        Vector3 delta = to - from;
        float length = delta.magnitude;
        if (length < 1e-4f) { poseMissed = true; return; }

        float strength = snapPending ? 1f : followStrength;
        Vector3 targetPosition = Vector3.Lerp(from, to, along);
        Quaternion targetRotation = Quaternion.FromToRotation(Vector3.up, delta / length);
        float thickness = RestraintCore.GetAvatarHeightScale(targetPlayer, referenceEyeHeight) * girth;

        transform.position = Vector3.Lerp(transform.position, targetPosition, strength);
        transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, strength);
        transform.localScale = new Vector3(thickness, length * lengthScale, thickness);
    }
}
