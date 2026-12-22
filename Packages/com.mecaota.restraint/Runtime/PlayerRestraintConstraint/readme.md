# PlayerRestraintConstraint

## 概要

`RestraintCore` に装着されたプレイヤーがローカルプレイヤー（自分）のとき、`SetVelocity` で自分をこの GameObject の位置へ拘束します（`PlayerBoneConstraint` とは異なり、オブジェクトではなくプレイヤー側を動かします）。

`SetVelocity` は本人のクライアントにしか効かないため、他人の装着では駆動せず、自分のクライアント上でのみ動作します。他人が拘束される様子は VRChat 標準の位置同期で共有されます。リスポーン・退室・解除処理は `RestraintCore` 側が担います。

`RestraintCore` の `Receivers` に登録するか、Core と同じ GameObject に配置してください。非アクティブ中にイベントを取りこぼしても、再有効化時と毎フレームの状態確認で追いつきます。

Core と同じ GameObject またはその子オブジェクトに配置して固定位置へ拘束する場合は、Core の `Follow Position`（既定 `true`。あわせて `Follow Rotation` / `Follow Scale` も）を **OFF** にしてください。追従が ON のままだとアンカー自体が装着ボーンへ追従し、固定位置に留められません（また、`PlayerRestraintConstraint` は `BehaviourSyncMode.None` のため、SyncMethod 混在の警告を避ける場合は Core の子や別オブジェクトに配置して `Receivers` へ登録してください）。

## 設定項目

### コア

- **Core**: 装着状態を持つ `RestraintCore`。未設定なら同じ GameObject → 親 の順で自動取得します
- **Channel**: 反応する装着元 ID（既定 `-1` = すべての装着元に反応）

### ターゲット設定

- **Target Bone**: 拘束の基準にするボーン（このボーンがオブジェクト位置へ来るよう制御、既定 `Hips`）

### 拘束設定

- **Follow Strength**: 拘束の強さ（`差分 / dt` に掛ける倍率、既定 `1`）。Inspector 上に `[Range]` 制限はないため、0〜1 以外の値も指定できます
- **Position Offset**: 拘束位置のオフセット（ワールド座標、既定 `(0, 0, 0)`）
- **Snap To Player On Attach**: ON にすると、装着直後の最初の有効フレームでオブジェクトをプレイヤーのボーン位置へ移動し、現在地から拘束を始めます（既定 `false`）

### 軸無視設定

- **Ignore X / Ignore Y / Ignore Z**: 指定した軸方向の速度補正を無効にします（既定 `false`）

### 解除

- **Reset On Detach**: 拘束中に解除または非アクティブ化されたとき、初期のローカル位置へ戻します（既定 `true`）

## 接地時の補正

プレイヤーが接地している（`IsPlayerGrounded()`）間は、拘束位置の Y 座標をボーンの Y 座標以上（`Mathf.Max(restraintPosition.y, bonePosition.y)`）に引き上げ、地面へめり込まないよう補正します。

## 公開メソッド・フィールド

- `OnBoneAttach()` / `OnBoneDetach()`: Core からの通知を受けて `Resync()` を実行します
- `Resync()`: Core の状態と `channel` の一致を読み直し、対象がローカルプレイヤーなら拘束を開始、それ以外なら停止します
- `targetPlayerId`: Core が装着しているプレイヤー ID（`-1` = 未装着、読み取り専用）。他プレイヤーが装着中の場合も値が入ります
- `dynamicOffset`: 外部スクリプト（揺れ表現など）が毎フレーム書き込むワールド座標の動的オフセット。`Position Offset` に加算され、拘束停止・非アクティブ化時に `(0, 0, 0)` へ戻ります
- `IsAttached()`: ローカルプレイヤーがこの拘束で現在駆動中なら `true`
