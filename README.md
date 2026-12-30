# Player Restraint Scripts

> [!NOTE]
> 開発は複数パッケージをまとめたモノレポ [vrc-scripts](https://github.com/mecaota/vrc-scripts) へ移行中です。1.0.0 になるまでは、このリポジトリと vrc-scripts の両方を更新します。VCC / ALCOM に登録済みの URL は、そのまま使えます。

VRChat ワールド向けの拘束ギミック用 UdonSharp スクリプト集です。ボーンへの追従、プレイヤーの位置拘束、接触による装着、速度制限、糸の描画を組み合わせてギミックを作成できます。

## 導入方法

### VCC / ALCOM から導入する（推奨）

1. [配布ページ](https://github.pito.run/vrc-restraint-scripts/) を開き、上部の **Add to VCC** ボタンを押します。
   反応しない場合は、VCC の `Settings` → `Packages` → `Add Repository` に次の URL を追加してください。

   ```text
   https://github.pito.run/vrc-restraint-scripts/index.json
   ```

2. 対象プロジェクトの `Manage Project` から **Player Restraint Scripts** を追加します。

### 手動で導入する

[Releases](https://github.com/mecaota/vrc-restraint-scripts/releases) から `.unitypackage` をダウンロードし、プロジェクトへインポートしてください。

## 動作環境

- Unity 6000.0.67f1
- VRChat SDK - Worlds 3.10.0 以上（UdonSharp）。ワールド向けパッケージのため、VCC / ALCOM ではアバター用プロジェクトには表示されません

## 収録スクリプト

| スクリプト | 概要 | 詳細 |
| --- | --- | --- |
| [RestraintCore](#restraintcore) | 装着状態の同期、ボーン追従、装着・解除イベントの発火を行う基幹部品 | [readme.md](Packages/com.mecaota.restraint/Runtime/Core/readme.md) |
| [PlayerBoneConstraint](#playerboneconstraint) | `RestraintCore` の装着先ボーンへオブジェクトを追従させる | [readme.md](Packages/com.mecaota.restraint/Runtime/PlayerBoneConstraint/readme.md) |
| [PlayerBonePairConstraint](#playerbonepairconstraint) | 2 本のボーンの間にオブジェクトの位置・向き・長さと太さを合わせる | [readme.md](Packages/com.mecaota.restraint/Runtime/PlayerBonePairConstraint/readme.md) |
| [PlayerRestraintConstraint](#playerrestraintconstraint) | `RestraintCore` に装着されたローカルプレイヤーをオブジェクト位置に拘束する | [readme.md](Packages/com.mecaota.restraint/Runtime/PlayerRestraintConstraint/readme.md) |
| [MovePositionByContact](#movepositionbycontact) | 接触したプレイヤーの最寄りボーンへ空いている `RestraintCore` を装着する | [readme.md](Packages/com.mecaota.restraint/Runtime/MovePositionByContact/readme.md) |
| [PlayerPullController](#playerpullcontroller) | `RestraintCore` に装着されたローカルプレイヤーを目標位置へ引き寄せる | — |
| [PlayerEncumbranceController](#playerencumbrancecontroller) | 移動速度・ジャンプ・重力の制限を重ね掛けし、動きにくさも管理する | [readme.md](Packages/com.mecaota.restraint/Runtime/PlayerEncumbranceController/readme.md) |
| [ObjectPullPush](#objectpullpush) | 対象オブジェクトを引き寄せる・押し出す | — |
| [StickyLine](#stickyline) | 2 点間に糸状の線を `LineRenderer` で描画する | — |

構成全体や変更履歴は [パッケージ README](Packages/com.mecaota.restraint/README.md) をご覧ください。

### ネットワーク同期の仕組み

`RestraintCore` と `PlayerEncumbranceController` は Manual 方式の Udon 同期（`[UdonSynced]`）を行います。
それ以外の 7 スクリプトは Udon 同期を行わず、`RestraintCore` の状態読み取りや外部呼び出しに応じて各クライアント上で動作します。

なお、`PlayerRestraintConstraint` や `PlayerPullController` の移動制御（`SetVelocity`）は、ローカルプレイヤー自身のクライアントでのみ機能します。他プレイヤーの動きは VRChat 標準の位置同期で共有されます。

### 基本的な組み合わせ

「触れたプレイヤーを指定した位置に拘束する」ギミックは次の構成で作成できます。

1. 拘束の基準位置にしたいオブジェクトへ `RestraintCore` を追加し、`Follow Position` を **OFF** にします（ハブ専用：`Follow Position` / `Follow Rotation` / `Follow Scale` をすべて OFF、GameObject は常時アクティブにします）。既定の `Follow Position = true` のままだと、Core と同居・子配置した拘束アンカー自体が装着ボーンへ追従してしまい、指定した固定位置にプレイヤーを留められません。
2. 同じオブジェクトまたは子オブジェクトに `PlayerRestraintConstraint` を追加します（`RestraintCore` は `Manual`、`PlayerRestraintConstraint` は `None` のため、SyncMethod 混在の警告を避けたい場合は子オブジェクトに配置して `Core` の `Receivers` へ登録してください）。`Core` には手順 1 の `RestraintCore` を指定してください（同一 GameObject や親にある場合は自動取得されます）。なお、触れた現在地で拘束を始めたい場合は `Snap To Player On Attach` を ON にします。
3. プレイヤーが触れる Trigger Collider 等を持つオブジェクトに `MovePositionByContact` を追加し、`Cores` に手順 1 の `RestraintCore` を指定します。
4. プレイヤーが触れると、`MovePositionByContact` が最寄りボーンを検出して空いている `RestraintCore` へ装着します。装着状態が全クライアントへ同期され、`PlayerRestraintConstraint` がそのプレイヤーを拘束位置へ引き留めます。

### RestraintCore

「どのプレイヤーの、どのボーンに、どのオフセットと装着元 ID（`channel`）で装着されているか」を Manual 同期し、自身のボーン追従と装着・解除イベントの発火を行う基幹コンポーネントです。退室・リスポーン時の自動解除や所有権の管理も行います。

| 項目 | 説明 | 既定値 |
| --- | --- | --- |
| Default Bone | ボーン未指定の装着で使うボーン | `Hips` |
| Default Channel | 装着元 ID を省略したときに記録する `channel` | `0` |
| Follow Position / Rotation / Scale | 自身の GameObject をボーンに追従させるか | `true` / `false` / `false` |
| Capture Offset On Attach | 装着時の自身とボーンの相対位置・回転を記録するか | `false` |
| Position Offset / Rotation Offset | 固定オフセット（ボーン座標系） | `(0, 0, 0)` |
| Reference Eye Height / Scale Multiplier | 目線の高さがこの値のとき `Scale Multiplier` を等倍で適用 | `2` / `(1, 1, 1)` |
| Allow Replace | 他プレイヤーを装着中に別プレイヤーで上書きできるか | `false` |
| Detach On Respawn / Reset On Detach | リスポーン時に解除するか / 解除時に初期姿勢へ戻すか | `true` / `true` |
| Network Event Target / Receivers | 通知先と送信方式（同梱部品には `Self` を推奨） | `Self` / 空 |
| Attach / Detach Event Name | `Receivers` へ送るイベント名 | `OnBoneAttach` / `OnBoneDetach` |
| Notify Siblings | 同一 GameObject の他 UdonBehaviour へ固定イベントを送るか | `true` |
| Requested Player Id / Bone / Channel | `AttachRequested()` / `SetBoneRequested()` 用の事前引数 | `-1` / `Hips` / `0` |

詳しい API や仕様は [Core/readme.md](Packages/com.mecaota.restraint/Runtime/Core/readme.md) をご覧ください。

### PlayerBoneConstraint

`RestraintCore` に装着されたプレイヤーのボーンへオブジェクトを追従させます（Unity の Position Constraint のプレイヤー版）。`Core` の `OnBoneAttach` / `OnBoneDetach` と毎フレームの状態監視によって追従を開始・停止します。

| 項目 | 説明 | 既定値 |
| --- | --- | --- |
| Core | 装着状態を持つ `RestraintCore`（未設定なら自身 → 親から取得） | 空 |
| Use Core Bone | ON で `Core` の装着ボーン、OFF で `Target Bone` を追従 | `false` |
| Channel | 反応する装着元 ID（`-1` ですべての装着元に反応） | `-1` |
| Target Bone | `Use Core Bone` が OFF のときに追従するボーン | `Hips` |
| Follow Strength | 追従の強さ（`1` で即座に一致、初回は有効な姿勢が取れた時点で `1` でスナップ） | `1` |
| Follow Position / Position Offset | 位置追従の有効化とボーン座標系オフセット | `true` / `(0, 0, 0)` |
| Follow Rotation / Rotation Offset | 回転追従の有効化とオイラー角オフセット | `false` / `(0, 0, 0)` |
| Follow Scale / Scale Offset | 身長倍率に追従するか、および倍率 | `false` / `(1, 1, 1)` |
| Reference Eye Height | `Scale Offset` が等倍で適用される目線の高さ（m） | `2` |
| Reset On Detach | 追従中に解除・非アクティブ化されたとき初期姿勢へ戻すか | `true` |

公開メソッドと読み取り用フィールドは次のとおりです。

- `OnBoneAttach()` / `OnBoneDetach()` : `RestraintCore` から受ける通知メソッドです
- `Resync()` : `Core` の装着状態と `channel` を読み直し、追従を切り替えます
- `IsAttached()` : 追従中かつ対象プレイヤーが在室中なら `true` を返します
- `targetPlayerId` : 追従中のプレイヤー ID です（`-1` = 未追従、読み取り専用）

詳しい仕様は [PlayerBoneConstraint/readme.md](Packages/com.mecaota.restraint/Runtime/PlayerBoneConstraint/readme.md) をご覧ください。

### PlayerBonePairConstraint

`PlayerBoneConstraint` を継承し、2 本のボーンの間にオブジェクトの位置・向き・長さと太さを合わせます。四肢や胴体に沿って棒状・帯状の装飾や拘束具を張る用途に向いています。

- 始点には `Target Bone`（または `Use Core Bone` が ON なら `Core` のボーン）、終点には `To Bone`（既定 `Neck`）を使います。
- 基底の `Follow Position` / `Follow Rotation` / `Follow Scale` と各オフセットは使用しません。

詳しい仕様は [PlayerBonePairConstraint/readme.md](Packages/com.mecaota.restraint/Runtime/PlayerBonePairConstraint/readme.md) をご覧ください。

### PlayerRestraintConstraint

`RestraintCore` に装着されたプレイヤーが自分のクライアントと一致するとき、`SetVelocity` で自分をこのオブジェクトの位置へ拘束します。`PlayerBoneConstraint` の継承ではなく独立したコンポーネントです。

| 項目 | 説明 | 既定値 |
| --- | --- | --- |
| Core | 装着状態を持つ `RestraintCore`（未設定なら自身 → 親から取得） | 空 |
| Channel | 反応する装着元 ID（`-1` ですべての装着元に反応） | `-1` |
| Target Bone | 拘束の基準にするボーン（このボーンをオブジェクト位置へ寄せる） | `Hips` |
| Follow Strength | 拘束の強さ（位置差分 ÷ `dt` に掛ける倍率、範囲制限なし） | `1` |
| Position Offset | 拘束位置のオフセット（ワールド座標） | `(0, 0, 0)` |
| Snap To Player On Attach | ON なら装着直後の初回更新でオブジェクトをプレイヤーのボーン位置へ移動し、その場で拘束を始める | `false` |
| Ignore X / Ignore Y / Ignore Z | 指定した軸方向の拘束を無視する | `false` |
| Reset On Detach | 拘束中に解除・非アクティブ化されたとき初期ローカル位置へ戻すか | `true` |

- プレイヤーが接地中は拘束位置の Y 座標をボーンの Y 以上に保ち、地面へ埋まらないよう補正します。
- `OnBoneAttach()`、`OnBoneDetach()`、`Resync()`、`IsAttached()`、読み取り用 `targetPlayerId`、外部から毎フレーム書き込める動的オフセット `dynamicOffset` を備えています。

詳しい仕様は [PlayerRestraintConstraint/readme.md](Packages/com.mecaota.restraint/Runtime/PlayerRestraintConstraint/readme.md) をご覧ください。

### MovePositionByContact

プレイヤーの接触（`OnPlayerTriggerEnter` / `OnPlayerCollisionEnter` / `OnPlayerParticleCollision`）を検知し、最も近い主要ボーンへ空いている `RestraintCore` を装着します。装着処理は接触した本人のクライアントのみが実行し、`Core` の同期で全員へ共有されます。

| 項目 | 説明 | 既定値 |
| --- | --- | --- |
| Cores | 装着先の `RestraintCore` 配列（空なら自身とアクティブな子から自動収集） | 空 |
| Channel | 装着時に `RestraintCore` へ記録する装着元 ID | `0` |

`Cores` のうち `targetPlayerId >= 0`（装着中）の要素はスキップし、最初に空いている Core へ装着します。GameObject のアクティブ状態は変更しません。Trigger Collider や Send Collision Messages を有効にした Particle System と組み合わせて使います。

詳しい仕様は [MovePositionByContact/readme.md](Packages/com.mecaota.restraint/Runtime/MovePositionByContact/readme.md) をご覧ください。

### PlayerPullController

`Cocoons` に指定した `RestraintCore` へローカルプレイヤーが装着されると、`Pull Anchor` に向けて水平方向へ一定速度で引き寄せます。移動入力による抵抗や自己移動も設定できます。

| 項目 | 説明 | 既定値 |
| --- | --- | --- |
| Pull Anchor | 引き寄せ先の目標 `Transform` | 空 |
| Cocoons / Channel | 監視する `RestraintCore` 配列と対象の装着元 ID（`-1` ですべて） | 空 / `-1` |
| Exclusive Cores / Exclusive Channel | 自分が装着されている間は引き寄せを停止する `RestraintCore` 配列と ID | 空 / `-1` |
| Hide On Pull | 捕獲時にローカルでのみ非アクティブ化するオブジェクト（自動復帰はしない） | 空 |
| Pull Speed | 基本の引き寄せ速度（m/s） | `2.0` |
| Resistance Strength | 移動入力が引き寄せ速度を弱める強さ（0〜1） | `1.0` |
| Min Pull Speed | 最大入力時に残る引き寄せ速度（m/s） | `0.0` |
| Move Allow / Move Speed | 入力方向への自己移動の割合 / 基準速度（`0` 以下で歩行速度を使用） | `1.0` / `0` |
| Arrive Distance | この水平距離以下まで近づくと引き寄せを停止（拘束は維持） | `0.6` |
| Ramp Up Time / Max Accel / Dead Zone | 立ち上がり時間（秒）/ 加速度上限（m/s²）/ 入力の不感帯 | `0.4` / `12` / `0.05` |

### PlayerEncumbranceController

ローカルプレイヤーの移動速度（歩く・走る・横移動）・ジャンプ・重力の制限を複数ギミックから重ね掛けし、解除時に元の値へ復元します。プレイヤーごとの動きにくさ（`0`〜`255`、もがき操作で減少）も Manual 同期で管理します。

- **まとめ役**: `VRCPlayerObject` テンプレートのルートに置くと、各プレイヤーの複製が元の値の保存・復元と動きにくさの管理を受け持ちます。
- **窓口**: シーン上の任意オブジェクトに置くと、`SendCustomEvent`（`SetSpeed` / `AddSpeed` / `SubtractSpeed` / `ResetSpeed`）や `RestraintCore` 連動で速度を変える入口になります。

詳しい導入手順と API は [PlayerEncumbranceController/readme.md](Packages/com.mecaota.restraint/Runtime/PlayerEncumbranceController/readme.md) をご覧ください。

### ObjectPullPush

対象オブジェクトをこのオブジェクトへ引き寄せる（`Pull`）、または押し出す（`Push`）コンポーネントです。

- `SetTargetObjects()` で渡した対象は `Rigidbody` の有無をキャッシュし、あれば `AddForce(..., ForceMode.Impulse)` で力を加えます。
- Inspector で設定した対象、および `Rigidbody` が無い対象は、座標を直接移動します。
- `VRC_Pickup` と併用すると、`Interact` でモードを切り替え、`Use` を押している間だけ連続動作します。

| 項目 | 説明 | 既定値 |
| --- | --- | --- |
| Min Distance | この距離未満の対象には作用しない | `0.1` |
| Target Objects | 引き寄せ・押し出し対象の配列 | 空 |
| Force | 引き寄せ・押し出しの強さ | `5` |
| Enable Interact Toggle | `Interact` で `Pull` / `Push` を切り替えるか | `true` |
| Mode | `Pull`（引き寄せ）または `Push`（押し出し） | `Pull` |
| Auto Update | 毎フレーム自動で実行するか（Pickup の `Use` 中は自動で有効） | `false` |

他のスクリプトから呼び出せるメソッドは次のとおりです。

- `SetPullMode(PullPushMode newMode)` : `Pull` / `Push` を設定します
- `SetTargetObjects(GameObject[] objs)` : 対象オブジェクトを設定し `Rigidbody` をキャッシュします
- `DoAction()` : その場で 1 回実行します

### StickyLine

`Target Object` からこのオブジェクトの位置へ `LineRenderer` で 1 本の糸を描画します。同じ GameObject に `LineRenderer` が必須です。描画中は `Target Object` を参照するため、必ず設定してください。

たわみは [spider-shader](https://github.com/mecaota/spider-shader) の `SpiderSilk` シェーダーで描画します。マテリアルに `SpiderSilk` を割り当て、`LineRenderer` の `Texture Mode` を `Stretch` に設定してください。他マテリアルでは直線になり、`Tile` のままでは最初の 1m のみ曲がります。線の太さは `LineRenderer` の Width で調整しますが、既定のままでは幅約 1m になるため、0.07 などの値へ変更してください。

| 項目 | 説明 | 既定値 |
| --- | --- | --- |
| Target Object | 線の始点となる `GameObject` | 空 |
| Core | 指定すると装着中だけ `LineRenderer` を有効化（未指定なら表示を変えない） | 空 |
| Channel | `Core` を参照するときに反応する装着元 ID（`-1` ですべてに反応） | `-1` |
| Sag Amount | 糸の長さ 1m あたりのたわみ（m）。`SpiderSilk` 使用時のみ有効で `0` で直線 | `0.06` |

## ライセンス

[MIT No Attribution (MIT-0)](LICENSE)

## 作者

[mecaota](https://github.com/mecaota/)
