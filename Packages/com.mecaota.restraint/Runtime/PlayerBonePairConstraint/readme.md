# PlayerBonePairConstraint

## 概要

`PlayerBoneConstraint` を継承し、2 本のボーンの間にこの GameObject の位置・向き・長さと太さを合わせる追従器です。四肢や胴体に沿って棒状・帯状の拘束具や装飾を張る用途に使います。

始点には基底の `Target Bone`（`Use Core Bone` が ON なら Core のボーン）、終点には `To Bone` を使います。オブジェクトの Y 軸を始点→終点の向きに揃え、ロールは始点ボーンの回転に合わせます。`Y` スケールは「2 点間の長さ × `Length Scale`」に設定されます。

アバターに無いボーン（`Neck` や `UpperChest` など）は `TryGetBonePoseOrParent` で親へさかのぼって取得します。始点と終点の距離が `1e-4f` 未満（同一ボーンになった場合など）のときは、向きに始点ボーンの上方向（`fromRot * Vector3.up`）を代用し、位置を始点へ合わせます（`Y` スケールはほぼ `0` になります）。

## 設定項目

基底の `PlayerBoneConstraint` の設定に加えて次の項目があります。

### ペア追従設定

- **To Bone**: 終点側のボーン（既定 `Neck`）
- **Along**: 始点→終点の線上の配置位置（`0` = 始点、`0.5` = 中点、`1` = 終点、既定 `0.5`）
- **Length Scale**: Y スケールに掛ける倍率（既定 `1`）
- **Girth**: X と Z の太さ（アバター身長倍率 × この値、既定 `0.12`。基準の目線高さは基底の `Reference Eye Height`）

## 前提

- 親の `lossyScale` が `1` であること
- 表示するメッシュが 1 単位（Cube など）であること

## 基底の項目のうち効かないもの

- `Follow Position` / `Position Offset`
- `Follow Rotation` / `Rotation Offset`
- `Follow Scale` / `Scale Offset`
- `Use Core Bone` は始点のみに効きます（終点は常に `To Bone`）
