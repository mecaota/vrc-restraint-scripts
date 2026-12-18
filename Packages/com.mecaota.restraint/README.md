# vrc_restraint_scripts

拘束できる VRChat のワールドギミック用スクリプト集です。

## 構成

```text
RestraintCore (Runtime/Core)      … 基幹。装着状態(プレイヤー/ボーン/オフセット/channel)を同期し、
                                    装着・解除イベントを送る。ボーン取得 static ヘルパも公開
├ PlayerBoneConstraint            … Core の通知を受け、オブジェクトをボーンへ追従させる
├ PlayerBonePairConstraint        … 2 本のボーン間に位置・向き・長さと太さを合わせる
├ PlayerRestraintConstraint       … Core の対象が自分のとき、SetVelocity で自分をオブジェクト位置へ拘束する
├ StickyLine                      … 2 点間の糸を描画(Core 指定時は装着中のみ表示)
├ MovePositionByContact           … 接触したプレイヤーの最寄りボーンへ空き Core を装着する
└ PlayerPullController            … Core に装着された自分を引き寄せる

ObjectPullPush                    … (Core と独立)対象オブジェクトを引き寄せる・押し出す
PlayerEncumbranceController       … (Core と独立)複数ギミックからの速度・ジャンプ・重力の制限を重ね掛けし復元する。
                                    PlayerObject 複製がまとめ役(動きにくさ 0〜255 も同期)、他は窓口となる
```

FukuroUdon は必須ではありません。装着のトリガーは `ActiveRelayToUdonBehaviour` 等から `RestraintCore` の `AttachLocalPlayer` / `DetachSelf` / `Detach` / `Toggle` を `SendCustomEvent` で呼ぶだけで連携できます。

## RestraintCore

拘束ギミックの基幹コンポーネントです。「どのプレイヤーの・どのボーンに・どのオフセットと装着元 ID（`channel`）で装着されているか」を Manual 同期で全クライアントへ共有します。

- 同期状態をもとに、自身のボーン追従（位置・回転・身長スケール）と装着・解除イベントの発火を行います。遅入室者にも同じ状態が復元されます。
- 退室・リスポーン時の自動解除や所有権の管理も Core が行います。
- 1 つの Core が 1 人分の装着セッションを担当します。複数の装飾を動かしたいときは、`PlayerBoneConstraint` 等を `Receivers` へ登録するか、同じ GameObject に配置してください。
- 通知イベントは、`Receivers` へは指定したイベント名で、同一 GameObject の他 UdonBehaviour へは固定名 `OnBoneAttach` / `OnBoneDetach` で送信されます（`Receivers` 側の既定値も同じです）。
- Core の GameObject は常時アクティブにしてください（非アクティブだと同期を受信できません）。

ボーン取得用の static ヘルパも公開しています。`TryGetBonePose`、`TryGetBonePoseOrParent`、`ParentBone`、`FindClosestBone`、`GetAvatarHeightScale` を利用できます。`TryGetBonePoseOrParent` は、アバターに無いボーンを親へさかのぼって代替ボーンから位置と回転を取得します。

詳細は [Runtime/Core/readme.md](Runtime/Core/readme.md) をご覧ください。

## PlayerBoneConstraint / PlayerRestraintConstraint

どちらも `RestraintCore` を参照する追従器です。Core からの `OnBoneAttach` / `OnBoneDetach` で追従を開始・停止し、通知を取りこぼしても Core の状態を毎フレーム監視して追いつきます。

- `PlayerBoneConstraint` は、Core に装着されたプレイヤーのボーンへオブジェクトを追従させます。`Use Core Bone` が ON なら Core の装着ボーン、OFF なら自身の `Target Bone` を参照します。
- `PlayerRestraintConstraint` は逆に、Core の対象がローカルプレイヤーのときだけ `SetVelocity` で自分をオブジェクト位置へ拘束します。他プレイヤーの拘束はそれぞれのクライアントで駆動され、VRChat 標準の位置同期で共有されます。

## PlayerPullController

`Cocoons` に登録した `RestraintCore` へローカルプレイヤーが装着されると、`Pull Anchor` へ向けて一定速度で水平に引き寄せます。`SetVelocity` はローカル専用のため、各クライアントで自分自身だけを駆動し、他プレイヤーには位置同期で反映されます。

捕縛の判定は毎フレーム `Cocoons` を走査し、`targetPlayerId == LocalPlayer.playerId` かつ `IsAttachedOnChannel(channel)` が満たされるかで行います。そのため、退室やリスポーンで Core が解除されると引き寄せも自動で停止します。`Exclusive Cores`（`Exclusive Channel` で絞り込み可）に自分が装着されている間は、`SetVelocity` の競合を防ぐため引き寄せを停止します。

移動操作を行うと、入力量と `Resistance Strength`（`0`〜`1`、既定 `1.0`）に応じて引き寄せ速度が `Min Pull Speed` 側へ減衰します。あわせて `Move Allow` を調整することで、「遅いが自力で移動できる（`Move Allow = 1`, `Min Pull Speed = 0`）」と「移動不可・速度が落ちるだけ（`Move Allow = 0`, `Min Pull Speed > 0`）」を切り替えられます。捕獲時に `Hide On Pull` をローカルで非アクティブ化しますが、再アクティブ化は行いません。

## PlayerEncumbranceController

ローカルプレイヤーの移動速度・ジャンプ・重力の制限を複数ギミックから重ね掛けし、動きにくさ（`0`〜`255`）も管理するコンポーネントです。配置場所により役割が 2 つに分かれます。

- **まとめ役**（`VRCPlayerObject` テンプレートのルートに配置したローカル複製）: ギミック側が自分を holder として `Hold(holder, move, jump, gravity)` と `Release(holder)` を呼ぶだけで、元の値の保存と復元を受け持ちます。項目ごとに最も強い制限（最小値）を採用するため解除順に依存しません。最後の holder が外れると、まとめ役が設定した値のままの項目だけ元へ戻します。ギミックからは `PlayerEncumbranceController.Resolve(cached)` で取得してください。
- **動きにくさ（まとめ役のみ）**: `0`〜`255` の値を Manual 同期で保持し、本人端末から `_Add(int)` で増減できます。値が `Immobile At`（既定 `32`）未満の間は移動倍率を `1 - 値 / Immobile At` 以下へ落とし、以上で移動とジャンプを停止します。もがき操作ごとに `Recover Amount`（既定 `2`）だけ減少します。`Animator` を設定すると、全端末で float の `Amount`（`値 / 255`）と bool の `Immobile`（`値 >= Immobile At`）を更新します。`_Lock()` で値に関わらず移動・ジャンプを停止することもでき、リスポーンか `_Reset()` まで解除されません（同期と `Animator` には影響しません）。
- **窓口**（その他の場所に配置）: スクリプト無しで速度制限を使う入口です。`SetSpeed`、`AddSpeed`、`SubtractSpeed`、`ResetSpeed` を `SendCustomEvent` で受け取り、元の速度に対する倍率で移動速度を変更します。増減は範囲外に出た分も記録されるため、`SubtractSpeed` と `AddSpeed` を対で呼べば重なっても元に戻ります。`Core` を設定して `Receivers` へ登録すると、装着で `SetSpeed`、解除で `ResetSpeed` を自動実行します。
- **リスポーン時の挙動**: ローカルプレイヤーがリスポーンすると、まとめ役が登録中の全 holder を解除し、`_Reset()` で動きにくさとロックを初期化します。各インスタンスの速度倍率は維持されるため、コールバック順序に依存しないよう有効な全インスタンスが次フレームに `_ReapplySpeed` で現在の倍率を再適用します。

現在要求中の移動・ジャンプ倍率は `HeldMove()` / `HeldJump()` で取得できます（未制限時は `1`）。外部システムが上書きした実際の値とは異なる場合があります。詳細は [Runtime/PlayerEncumbranceController/readme.md](Runtime/PlayerEncumbranceController/readme.md) をご覧ください。

## 0.9.0 の変更点

- `PlayerBonePairConstraint` を新設（`Runtime/PlayerBonePairConstraint`）。`PlayerBoneConstraint` を継承し、2 本のボーン間に位置・向き・長さと太さを合わせます。存在しないボーンは親へさかのぼって取得します。
- `PlayerEncumbranceController` に `_Lock()` を追加しました。動きにくさの値に関わらずリスポーンまたは `_Reset()` まで移動とジャンプを停止し、ロック中はもがき判定を行いません。ローカル専用のため同期と `Animator` は更新せず、窓口から呼ぶとまとめ役へ転送します。
- `PlayerEncumbranceController` で holder 枠（16 件）が満杯のときにも動きにくさの停止処理が効くよう修正しました。

## 0.8.0 の変更点

**破壊的変更:** `PlayerEncumbranceController` の `animator` に bool パラメーター `Immobile` を追加してください。未定義のまま値が変わると全端末で警告が出ます。

- `PlayerEncumbranceController` で `animator` に bool `Immobile`（`amount >= immobileAt`）を送信するよう変更しました。
- `immobileAt` を `amount` と共に同期するよう変更しました。スクリプトから変更した場合は `_Add(0)` を呼んでください。

**`StickyLine` の破壊的変更:**

- たわみ処理を spider-shader の `SpiderSilk` シェーダーへ移し、`randomOffsetRange`、`lineCount`、`lineWidth`、`segmentsPerMeter`、`keepRendererWidth` を廃止しました。
- マテリアルに `SpiderSilk` を指定し、`LineRenderer` の Texture Mode を `Stretch` に設定してください（他マテリアルでは直線、`Tile` では最初の 1m のみ曲がります）。
- `sagAmount` の単位を「たわみ（m）」から「長さ 1m あたりのたわみ（m）」へ変更しました。
- 線の太さは `LineRenderer` の Width で設定する方式に変更し、`Start()` での上書きを廃止しました（未設定だと約 1m 幅になるため手動で設定してください）。
- 糸は 1 本の帯になり、揺れはマテリアルの `Elastic Motion`（既定 `0.6`）で調整します。

**Unity 6 対応:**

- 対応 Unity バージョンを `6000.0.67f1` へ更新しました。

## 0.7.1 の変更点

- `ObjectPullPush` で `SetTargetObjects()` 経由の `Rigidbody` へ力を加える処理を、`ForceMode.VelocityChange` から「`force * rb.mass` を渡す `ForceMode.Impulse`」へ変更しました。Inspector で指定した対象は従来どおり座標を直接移動します。

## 0.7.0 の変更点

**破壊的変更:** 型名と配置構成を変更しました。旧バージョンからの更新時は参照の張り替えが必要です。

- `PlayerMovementLock` と `MovementDebuff` を `PlayerEncumbranceController`（`Runtime/PlayerEncumbranceController`）へ統合しました。`PlayerMovementLock` の GUID を引き継いでいるため、シーン上の旧 `MovementDebuff` は付け直しと設定の再入力が必要です。
- `PlayerMovementLock.prefab` と `ObjectName`、`movementLockPrefab` フィールドを削除し、ローカルプレイヤーの `VRCPlayerObject` 複製をまとめ役とする方式へ変更しました。利用側の `Resolve(cached, prefab)` は `Resolve(cached)` へ書き換えてください。
- 同期方式を `None` から `Manual` へ変更しました。Continuous 同期のコンポーネント（`VRCObjectSync` 等）と同じ GameObject には置かないでください。
- `Hold` / `Release` / `ReleaseAndRestore` / `Holds` / `Base*` / `Held*` / 速度イベント / `_Add` / `_Reset` / `StrongestHold` / `HeldRatio` / `Free` / `MaxHolders` の各 API とフィールド名は変更していません。

## 0.6.0 の変更点

- `MovementDebuff`（`Runtime/MovementDebuff`）を新設。`PlayerObject` テンプレートに配置し、プレイヤーごとの動きにくさ（`0`〜`255`）の Manual 同期、もがき解除、`Animator` 連携（`Amount`）を追加しました。

## 0.5.0 の変更点

- `RestraintCore` に `ParentBone(bone)` と `TryGetBonePoseOrParent(player, bone, out position, out rotation, out resolvedBone)` を追加しました。
- `PlayerMovementLock` に `HeldMove()` / `HeldJump()` を追加し、制限計算を `StrongestHold` / `HeldRatio` へ切り出しました。
- EditMode テスト（`Tests/Editor`）を追加しました。

## 0.4.1 の変更点

- `PlayerMovementLock.prefab` の `UdonBehaviour` 同期方式をスクリプトに合わせて `None` に揃えました。

## 0.4.0 の変更点

- `PlayerMovementLock` に `SetSpeed` / `AddSpeed` / `SubtractSpeed` / `ResetSpeed` の速度イベントを追加し、窓口として機能する構成に対応しました。

## 0.3.0 の変更点

- `PlayerMovementLock` を新設しました。
- `StickyLine` に `keepRendererWidth` を追加しました。
- `PlayerRestraintConstraint` に `dynamicOffset` を追加しました。

## 0.2.0 の変更点（旧バージョンからの移行）

- `RestraintCore` を新設し、装着状態の同期・イベント通知・退室およびリスポーン時の解除処理を統合しました。
- `PlayerBoneConstraint` と `PlayerRestraintConstraint` を `Core` 参照方式へ改め、`SetTargetPlayer` / `SetTargetBone` / `Detach` を廃止しました。`resetPositionOnDisable` は `resetOnDetach` へ改名しました。
- `PlayerPullController` / `MovePositionByContact` の参照先を `RestraintCore[]`（`cocoons` / `exclusiveCores` / `cores`）へ変更しました。
- `StickyLine` に `core` を追加し、装着中のみの描画に対応しました。
- `RestraintCore` に装着元 ID（`channel`）の同期を追加しました。
