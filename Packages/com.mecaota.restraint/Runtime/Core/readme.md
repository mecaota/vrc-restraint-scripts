# RestraintCore

## 概要

拘束ギミックの基幹コンポーネントです。「どのプレイヤーの・どのボーンに・どのオフセットと装着元 ID（`channel`）で装着されているか」を Manual 同期で全クライアントへ共有します。

同期状態をもとに、自身のボーン追従（位置・回転・身長スケール）と装着・解除イベントの発火を行います。遅入室者にも同じ装着状態が復元され、退室・リスポーン時の解除と所有権の管理も Core が行います。

1 つの Core が 1 人分の装着セッションを担当します。同じプレイヤーに複数の装飾を付けたい場合は、`PlayerBoneConstraint` 等の追従器を `Receivers` に登録するか、同じ GameObject に配置してください。

## 使い方（FukuroUdon との組み合わせ）

```text
Gimmick/
  Core             RestraintCore（常時アクティブ） ← 追従器や装飾を同居、または Receivers に登録
  Trigger          ActiveRelayByPlayerTrigger（acceptPlayer=Self, ToggleActive, gameObjects=[Relay]）
  Relay (inactive) ActiveRelayToUdonBehaviour（networkEventTarget=Self,
                     active:   [Core] "AttachLocalPlayer"
                     inactive: [Core] "DetachSelf"）
```

- 装着のトリガーには、ActiveRelay 等から `AttachLocalPlayer` / `DetachSelf` / `Detach` / `Toggle` を `SendCustomEvent` で呼び出します。
- FukuroUdon 側のコンポーネントを `Receivers` に入れ、`Attach Event Name` / `Detach Event Name` で任意のイベントを通知することもできます。

## 呼び出せるメソッドと公開メンバー

### SendCustomEvent 対応メソッド（引数なし）

| メソッド | 内容 |
| --- | --- |
| `AttachLocalPlayer()` | ローカルプレイヤーを `Default Bone`・`Default Channel` で装着 |
| `Detach()` | 誰が呼んでも解除（救助用） |
| `DetachSelf()` | 装着対象が自分のときだけ解除 |
| `Toggle()` | 未装着なら `AttachLocalPlayer()`、装着中なら `Detach()` |
| `AttachRequested()` | `Requested Player Id` / `Requested Bone` / `Requested Channel` で装着 |
| `SetBoneRequested()` | `Requested Bone` へボーンを変更 |

### スクリプト用 API

- `Attach(int playerId)` : `Default Bone`・`Default Channel` で装着します（成否を `bool` で返します）
- `AttachToBone(int playerId, HumanBodyBones bone)` : 指定ボーンへ `Default Channel` で装着します
- `AttachToBoneOnChannel(int playerId, HumanBodyBones bone, int attachChannel)` : ボーンと装着元 ID を指定して装着します
- `SetTargetBone(HumanBodyBones bone)` : 装着中ならボーンを変更して再同期し、未装着なら `Default Bone` を更新します
- `SetOffset(Vector3 position, Vector3 eulerRotation)` : `positionOffset` / `rotationOffset` を更新します。装着中なら同期用オフセットも更新して再同期し、次回の `PostLateUpdate` 追従から反映します（イベントは発火しません）
- `IsAttached()` / `IsAttachedTo(int playerId)` / `IsAttachedOnChannel(int filterChannel)` / `IsLocalPlayerAttached()` / `GetTargetPlayer()` : 現在の装着状態や対象プレイヤーを取得します
- `[NetworkCallable]` `RequestAttach(int playerId, int bone, int attachChannel)` / `RequestDetach()` : `SendCustomNetworkEvent(NetworkEventTarget.Owner, ...)` で送るとオーナー側で先着順に処理されます

### 読み取り用ミラーフィールド

非アクティブな UdonBehaviour へのメソッド呼び出しは無視されるため、状態監視にはこれらのフィールドを直接参照してください（外部からの書き込みは禁止）。

- `targetPlayerId` : 装着中のプレイヤー ID（`-1` = 未装着）
- `targetBone` : 装着中のボーン
- `channel` : 現在の装着元 ID。未装着時は直前の値が残るため、`targetPlayerId >= 0` または `IsAttachedOnChannel` と併せて参照してください

## イベント

装着・解除の遷移ごとに、各クライアントで 1 回ずつイベントを発火します。

1. `Receivers` の各 UdonBehaviour へ `Attach Event Name` / `Detach Event Name`（既定 `OnBoneAttach` / `OnBoneDetach`）を送信します。
   - `Network Event Target` が `Self` のときは各クライアントでローカル送信します（推奨）。
   - `All` / `Owner` / `Others` のときは、二重配信を防ぐためオーナーのクライアントのみがネットワーク送信します。同期なし（`None`）の UdonBehaviour はネットワークイベントを受け取れず遅入室者にも再送されないため、同梱部品を受け手にする場合は `Self` のままにしてください。
2. `Notify Siblings` が ON のときは、同じ GameObject 上の他の UdonBehaviour へ固定名 `OnBoneAttach` / `OnBoneDetach` をローカル送信します。

受信側は `public void OnBoneAttach()` / `public void OnBoneDetach()` を実装して状態を読み取ります（FukuroUdon の `ManualObjectSync` が使う `OnAttach` / `OnDetach` と競合しない名称にしています）。

## 設定項目

### ターゲット設定

- **Default Bone**: ボーン未指定の装着で使うボーン（既定 `Hips`）
- **Default Channel**: `AttachLocalPlayer` / `Attach` / `AttachToBone` で記録する装着元 ID（既定 `0`）

### 位置 / 回転 / スケール追従（この GameObject 自身）

- **Follow Position / Follow Rotation / Follow Scale**: 自身の GameObject をボーンに追従させるか（既定 `true` / `false` / `false`。ハブ専用ならすべて OFF）
- **Capture Offset On Attach**: ON にすると、装着時の自身とボーンの相対位置・回転をオフセットとして記録します（既定 `false`）。`TryGetBonePose` が失敗した場合や OFF のときは、下の固定オフセットを使います
- **Position Offset / Rotation Offset**: ボーン座標系の固定オフセット（既定 `(0, 0, 0)`）
- **Reference Eye Height / Scale Multiplier**: 目線の高さがこの値のとき、`Scale Multiplier` が等倍で適用されます（既定 `2` / `(1, 1, 1)`）

### 占有 / 解除

- **Allow Replace**: 他のプレイヤーを装着中に別プレイヤーで上書きを許すか（既定 `false`）
- **Detach On Respawn**: 対象プレイヤーがリスポーンしたら解除するか（既定 `true`）
- **Reset On Detach**: 解除時に初期のローカル位置・回転・スケールへ戻すか（既定 `true`）

### イベント通知

- **Network Event Target / Receivers / Attach Event Name / Detach Event Name / Notify Siblings**: 既定値は `Self` / 空 / `OnBoneAttach` / `OnBoneDetach` / `true`

### SendCustomEvent 用引数

`SendCustomEvent` は引数を渡せないため、事前にフィールドへ値を設定してから `AttachRequested()` / `SetBoneRequested()` を呼び出します。

- **Requested Player Id**: `AttachRequested()` が装着するプレイヤー ID（既定 `-1`）
- **Requested Bone**: `AttachRequested()` / `SetBoneRequested()` が使うボーン（既定 `Hips`）
- **Requested Channel**: `AttachRequested()` が使う装着元 ID（既定 `0`）

## 装着元 ID（channel）

複数のギミックが同じ Core プール（例: 対象ボーン × 対応人数分の Core 群）を共有するとき、「どのギミックが装着したか」を `channel` として Core が同期します。

- 追従器（`PlayerBoneConstraint` / `PlayerRestraintConstraint` / `StickyLine` / `PlayerEncumbranceController`）の `Channel` へギミック固有の値を指定すると、その `channel` の装着だけに反応します（`-1` = すべてに反応）。
- 例: 引き寄せギミックを `channel = 1`、その場拘束ギミックを `channel = 2` と決めておけば、空いている Core を共有して使い回せます。

## 同期と所有権

- 装着・解除を呼んだクライアントがオーナーになり、`RequestSerialization()` で全員へ配信します。
- 対象プレイヤーが退室すると全クライアントでローカル表示を解除し、オーナーが同期状態を掃除します。オーナー自身が退室した場合は、`OnOwnershipTransferred` で新オーナーが再送します。
- 同時に 2 人が装着した場合は後着が勝ち、負けた側は `OnBoneDetach` → `OnBoneAttach` の順で新しい装着へ切り替わります。

## ボーンを読む static ヘルパ

追従器や外部スクリプトから利用できる `public static` 関数を公開しています。

| 関数 | 内容 |
| --- | --- |
| `TryGetBonePose(player, bone, out position, out rotation)` | ボーンの位置・回転を取得。アバターに無いボーンや未ロード時は `false` |
| `TryGetBonePoseOrParent(player, bone, out position, out rotation, out resolvedBone)` | `bone` が取れなければ親へさかのぼり、最初に取れたボーンの位置・回転を返し、実際に使ったボーンを `resolvedBone` に入れる。`Hips` でも失敗した場合は `false`（`resolvedBone` は `bone` のまま） |
| `ParentBone(bone)` | Humanoid 階層で 1 つ上の親ボーンを返す（`Hips`・`LastBone`・範囲外は `Hips`） |
| `FindClosestBone(player, point)` | 主要 19 ボーンのうち `point` に最も近いボーンを返す（全滅時は `Hips`） |
| `GetAvatarHeightScale(player, referenceEyeHeight)` | 目線の高さが `referenceEyeHeight` のとき `1` になる倍率を返す |

### 省略できるボーンとさかのぼる順

Humanoid アバターでは `Neck`・`Chest`・`UpperChest`・`Shoulder`・指・つま先・目・顎が省略されることがあります。`TryGetBonePoseOrParent` は次の階層表に沿って親ボーンへさかのぼり、代替ボーンから姿勢を取得します。

| ボーン | 親 |
| --- | --- |
| `Spine` | `Hips` |
| `Chest` | `Spine` |
| `UpperChest` | `Chest` |
| `Neck` | `UpperChest` |
| `Head` | `Neck` |
| `LeftEye` / `RightEye` / `Jaw` | `Head` |
| `LeftShoulder` / `RightShoulder` | `UpperChest` |
| `UpperArm` | 同じ側の `Shoulder` |
| `LowerArm` | 同じ側の `UpperArm` |
| `Hand` | 同じ側の `LowerArm` |
| 各指の `Proximal` | 同じ側の `Hand` |
| 各指の `Intermediate` | 同じ指の `Proximal` |
| 各指の `Distal` | 同じ指の `Intermediate` |
| `LeftUpperLeg` / `RightUpperLeg` | `Hips` |
| `LowerLeg` | 同じ側の `UpperLeg` |
| `Foot` | 同じ側の `LowerLeg` |
| `Toes` | 同じ側の `Foot` |
| `Hips`（および `LastBone` 等の範囲外） | `Hips` |

最も深い指先からでも、自身を含め 11 ボーン目（親を 10 回たどった先）で `Hips` に到達します。`TryGetBonePoseOrParent` は安全のため最大 12 回の探索で必ず終了します。

### さかのぼって取ったボーンを使うときの注意

- `TryGetBonePoseOrParent` を使ってオフセットを扱う場合は、要求した `bone` ではなく実際に取得した `resolvedBone` の座標系を基準にしてください。
- どのボーンで解決されるかは、アバターのロード状況や表示制限によってクライアントごとに異なる場合があります。全クライアントで一致させたい場合は、装着する側で解決したボーンを同期してください。

## 注意

- **Core の GameObject は常時アクティブにしてください。** 非アクティブな UdonBehaviour は同期を受け取れず、追従も停止します。見た目の切り替えは子オブジェクトや `Receivers` 側で行います。
- **同じ GameObject** に他の UdonBehaviour を置く場合は、SyncMethod を **Manual** に揃えてください（混在すると SDK が警告します）。子や別の GameObject に同期なし（`None`）の追従器を置く構成には問題ありません。
- 追従処理はアニメーションおよび IK 適用後の姿勢を読むため `PostLateUpdate` で実行します。
- `Notify Siblings` が `true` のまま同じ GameObject 上の UdonBehaviour を `Receivers` にも登録すると、イベントが 2 回送信されます。
