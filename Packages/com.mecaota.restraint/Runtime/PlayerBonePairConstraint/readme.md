# PlayerBonePairConstraint

## 概要

`PlayerBoneConstraint` を継承し、2 本のボーンの間にこの GameObject の位置・向き・長さと太さを合わせる追従器です。
四肢や胴体に沿って棒状・帯状の拘束具や装飾を張る用途に使います。

始点には基底の `Target Bone`(または `Use Core Bone` が ON のときは Core のボーン)、終点には `To Bone` を使います。
オブジェクトの Y 軸を始点→終点の向きに揃え、ロールは始点ボーンの回転に追従します。
アバターに無いボーン(Neck や UpperChest など)は親へさかのぼって取得します。
さかのぼった結果、始点と終点が同じボーンになったときは、位置と向きだけ始点のボーンに合わせます。長さは 0 です。

## 設定項目

基底の `PlayerBoneConstraint` の設定に加えて次の項目があります。

### ペア追従設定

- **To Bone**: 終点側のボーン(既定 `Neck`。始点は `Target Bone`)
- **Along**: 始点→終点の線上の配置位置(0 = 始点、0.5 = 中点、1 = 終点)
- **Length Scale**: Y スケールに掛ける倍率(2 本のボーン間の長さ × この値)
- **Girth**: X と Z の太さ(アバター身長倍率 × この値。基準の目線の高さは基底の `Reference Eye Height`)

## 前提

- 親の `lossyScale` が 1 であること
- 表示するメッシュが 1 単位(Cube など)であること

## 基底の項目のうち効かないもの

- `Follow Position` / `Position Offset`
- `Follow Rotation` / `Rotation Offset`
- `Follow Scale` / `Scale Offset`
- `Use Core Bone` は始点だけに効きます(終点は常に `To Bone`)
