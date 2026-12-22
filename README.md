# Player Restraint Scripts

拘束できるVRChatのワールドギミック用スクリプト集です。
プレイヤーのボーンにオブジェクトを追従させる、プレイヤーをオブジェクトの位置に拘束する、接触したプレイヤーを捕まえる、といった動作を組み合わせて拘束ギミックを作るためのUdonSharpスクリプトを収録しています。

## 導入方法

### VCC / ALCOMから導入する（推奨）

1. [配布ページ](https://github.pito.run/vrc-restraint-scripts/)を開き、上部の**Add to VCC**ボタンを押してリポジトリを追加します。
   ボタンが反応しない場合は、VCCの`Settings` → `Packages` → `Add Repository`に次のURLを貼り付けてください。

   ```text
   https://github.pito.run/vrc-restraint-scripts/index.json
   ```

2. 対象プロジェクトの`Manage Project`から**Player Restraint Scripts**を追加します。

### 手動で導入する

[Releases](https://github.com/mecaota/vrc-restraint-scripts/releases)から`.unitypackage`をダウンロードし、プロジェクトにインポートしてください。

## 動作環境

- Unity 6000.0.67f1
- VRChat SDK - Worlds 3.10.0 以上（UdonSharp）。ワールド向けパッケージのため、VCC / ALCOM ではアバター用プロジェクトには表示されません

## 収録スクリプト

| スクリプト | 概要 |
| --- | --- |
| [PlayerBoneConstraint](#playerboneconstraint) | プレイヤーの指定したボーンにオブジェクトを追従させる |
| [PlayerBonePairConstraint](Packages/com.mecaota.restraint/Runtime/PlayerBonePairConstraint/readme.md) | 2本のボーンの間にオブジェクトの位置・向き・長さと太さを合わせる |
| [PlayerRestraintConstraint](#playerrestraintconstraint) | プレイヤーをオブジェクトの位置に拘束する |
| [MovePositionByContact](#movepositionbycontact) | 接触したプレイヤーを最寄りのボーンごとConstraintに割り当てる |
| [ObjectPullPush](#objectpullpush) | オブジェクトを引き寄せる / 押し出す |
| [StickyLine](#stickyline) | 2点間に糸のような線を描画する |

いずれのスクリプトもネットワーク同期は行わず、各クライアントで独立に動作します。
プレイヤーを動かす処理（`PlayerRestraintConstraint`）は自分自身のプレイヤーにのみ作用するため、他のスクリプトから`SetTargetPlayer`を呼ぶ場合は、対象プレイヤーのクライアントでも同じ呼び出しが行われるようにしてください。

### 基本的な組み合わせ

「触れたプレイヤーをその場に拘束する」ギミックは次の構成で作れます。

1. 拘束位置にしたいオブジェクトに`PlayerRestraintConstraint`を追加します（`Target Player Id`は`-1`のままにします）。
2. プレイヤーが触れるTrigger Colliderを持つオブジェクトに`MovePositionByContact`を追加し、`Bone Constraints`に手順1のオブジェクトを指定します。
3. プレイヤーが触れると、接触したオブジェクトの位置にもっとも近いボーンが選ばれ、空いているConstraintにそのプレイヤーが割り当てられて拘束が始まります。

### PlayerBoneConstraint

プレイヤーの指定したボーンにオブジェクトを追従させます。UnityのPosition Constraintのプレイヤー版です。
`Target Player Id`を他のスクリプトから設定することで、動的に追従対象を切り替えられます。

| 項目 | 説明 |
| --- | --- |
| Target Player Id | 追従するプレイヤーの`playerId`。`-1`で未設定 |
| Target Bone | 追従するボーン（`HumanBodyBones`） |
| Follow Strength | 追従の強さ（0〜1）。1で即座に追従します |
| Follow Position / Position Offset | 位置を追従するか、およびボーンの向きを基準にした位置オフセット |
| Follow Rotation / Rotation Offset | 回転を追従するか、および回転オフセット（オイラー角） |
| Follow Scale / Scale Offset | アバターの身長（目の高さ2mを基準）に応じてスケールを追従するか、およびスケール倍率。初期値は0なので利用時は設定してください |
| Reset Position On Disable | オブジェクトの無効化、プレイヤーの退室、リスポーン時に追従を解除して初期位置へ戻すか。falseの場合は追従を続けます |

他のスクリプトから呼び出せるメソッド:

- `SetTargetPlayer(int playerId)` : 追従対象を設定します。プレイヤーが見つからない場合は解除されます
- `SetTargetBone(HumanBodyBones bone)` : 追従するボーンを設定します
- `Detach()` : 追従を解除して初期位置へ戻します
- `IsAttached()` : 追従中かどうかを返します

### PlayerRestraintConstraint

`PlayerBoneConstraint`を継承し、逆にプレイヤーの指定したボーンがオブジェクトの位置に来るようにプレイヤーを拘束します。
割り当て直後の1フレームでオブジェクトがプレイヤーのボーン位置へ移動し、その後はプレイヤーの速度を制御してその位置に留めます。
プレイヤーの速度制御は、そのプレイヤー自身のクライアントでのみ有効です。

`PlayerBoneConstraint`の設定に加えて次の項目があります。

| 項目 | 説明 |
| --- | --- |
| Ignore X / Ignore Y / Ignore Z | 指定した軸方向の拘束を無視します（その軸方向には自由に動けます） |

- `Position Offset`は拘束位置（オブジェクト位置）へのオフセットとして使われます。
- `Follow Strength`は拘束の強さ（速度の倍率）として使われます。
- プレイヤーが接地している場合、拘束位置の高さはボーンの高さ以上に補正され、地面に埋まらないようになっています。

### MovePositionByContact

プレイヤーがこのオブジェクトに接触（`OnPlayerTriggerEnter` / `OnPlayerCollisionEnter` / `OnPlayerParticleCollision`）したとき、このオブジェクトの位置にもっとも近いプレイヤーのボーンを求め、空いている`PlayerBoneConstraint`にそのプレイヤーとボーンを割り当てます。
割り当てられたConstraintのオブジェクトはアクティブ化されます。

| 項目 | 説明 |
| --- | --- |
| Bone Constraints | 割り当て先の`PlayerBoneConstraint`（または`PlayerRestraintConstraint`）の配列。未指定の場合はアクティブな子オブジェクトから自動取得します |

TriggerのColliderや、CollisionモジュールでSend Collision Messagesを有効にしたParticle Systemなど、プレイヤーとの接触イベントが発生する設定と組み合わせて使います。

### ObjectPullPush

対象オブジェクトをこのオブジェクトへ引き寄せる（Pull）、または押し出す（Push）スクリプトです。
`SetTargetObjects()`で設定した対象に`Rigidbody`があれば力を加え、それ以外は座標を直接移動します。
Inspectorで設定した対象は`Rigidbody`の有無にかかわらず座標を直接移動します。
VRC Pickupと組み合わせると、`Interact`でモードを切り替え、`Use`ボタンを押している間だけ動作させられます。

| 項目 | 説明 |
| --- | --- |
| Min Distance | この距離より近い対象には力を加えません |
| Target Objects | 引き寄せ / 押し出しの対象（複数可） |
| Force | 引き寄せ / 押し出しの強さ |
| Enable Interact Toggle | `Interact`でPull / Pushを切り替えるか |
| Mode | `Pull`（引き寄せ）または`Push`（押し出し） |
| Auto Update | 毎フレーム自動で実行するか。Pickupの`Use`中は自動的に有効になります |

他のスクリプトから呼び出せるメソッド:

- `SetPullMode(PullPushMode mode)` : Pull / Pushを設定します
- `SetTargetObjects(GameObject[] objects)` : 対象オブジェクトを設定します
- `DoAction()` : その場で1回実行します

### StickyLine

`Target Object`からこのオブジェクトへ、糸状の線を`LineRenderer`で描画します。
拘束したプレイヤーと拘束元をつなぐ糸などの表現に使えます。同じオブジェクトに`LineRenderer`が必要です。

たわみは [spider-shader](https://github.com/mecaota/spider-shader) の`SpiderSilk`シェーダーが描きます。`LineRenderer`のマテリアルを`SpiderSilk`にし、Texture Mode を`Stretch`にしてください(ほかのマテリアルでは直線、`Tile`のままだと最初の1mだけたわみます)。
太さは`LineRenderer`の Width(倍率とカーブ)で決まり、`StickyLine`は上書きしません。既定のままだと幅約1mの帯になるので、旧版の Line Width の値(例 0.07)を入れてください。糸は1本の帯で、マテリアルの`Elastic Motion`(既定 0.6)で揺れます。止めたいときは0にしてください。

| 項目 | 説明 |
| --- | --- |
| Target Object | 線の始点となるオブジェクト |
| Sag Amount | 糸の長さ1mあたりのたわみ(m)。0で直線になります |

## ライセンス

[MIT No Attribution (MIT-0)](LICENSE)

## 作者

[mecaota](https://github.com/mecaota/)
