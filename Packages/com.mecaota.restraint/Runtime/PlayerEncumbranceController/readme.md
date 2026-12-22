# PlayerEncumbranceController

## 概要

ローカルプレイヤーの移動速度（歩く・走る・横移動）・ジャンプ・重力の制限を複数ギミックから重ね掛けし、解除時に元の値へ戻すコンポーネントです。プレイヤーごとの動きにくさ（`0`〜`255`）も持ちます。

配置場所によって役割が分かれます。なお、Manual 同期の対象は動きにくさと `Immobile At` のみで、速度・ジャンプ・重力の制限自体は各クライアントでローカル動作します。

- **まとめ役**: `VRCPlayerObject` テンプレートのルートに置いたローカルプレイヤー用複製。各ギミックから `Hold` / `Release` を受け付け、元の値の保存・復元と動きにくさの管理を受け持ちます。
- **窓口**: それ以外の任意の GameObject に置いたもの。`SendCustomEvent` で速度変更イベントを受け取り、自身を holder としてまとめ役へ制限を仲介します。

## 置き方と基本例

- **まとめ役**: `VRCPlayerObject` テンプレートのルートに 1 つ付けます。テンプレートの `Default Ratio` は `1`、`Core` は空のままにしてください（他人の複製もローカルの窓口として動作するため、既定で減速が入ると自分に影響します）。
- **窓口**: 任意の GameObject に付けます。まとめ役が見つかるまでは 1 秒ごとに制限を再適用します。

スクリプトから使う場合は `PlayerEncumbranceController.Resolve(cached)` でまとめ役を取得します（入室直後などで未複製の間は `null` を返します）。

```csharp
private PlayerEncumbranceController controller;

private PlayerEncumbranceController Controller()
{
    controller = PlayerEncumbranceController.Resolve(controller);
    return controller;
}

// 捕まえた: 移動を 1/10、ジャンプを 0 に。重力は変更しない
if (Controller() != null) controller.Hold(this, .1f, 0f, PlayerEncumbranceController.Free);
// 放した
if (Controller() != null) controller.Release(this);
```

## 重なりと復元の仕組み

- 最初の `Hold` で、その時点の歩く・走る・横移動・ジャンプ・重力を元の値として保存します。
- 複数の holder が同時に制限を掛けたときは、項目ごとに最小値（最も強い制限）を採用するため、解除の順序に依存しません。
- 最後の holder が外れると元の値へ復元します。元の重力が `0.01f` 未満（飛行中など）だった場合は `Fallback Gravity` に戻します。
- `Release` は、まとめ役が設定した値のまま残っている項目だけを戻します（外部システムが途中で変更した項目は上書きしません）。無条件で戻したい場合は `ReleaseAndRestore` を使います。
- holder 上限は `MaxHolders`（`16`）件です。16 件埋まっていてもまとめ役自身の専用枠は残るため、動きにくさと `_Lock()` は機能します。

## 動きにくさと拘束ロック（まとめ役のみ）

まとめ役はプレイヤーごとの動きにくさ（`amount`: `0`〜`255`）を持ちます。本人のクライアントのみが `_Add(int)` で増減でき、変更から 0.2 秒分の変化をまとめて `Immobile At` と共に Manual 同期で全端末へ送ります。

- 値が `Immobile At`（既定 `32`、1 以上にクランプ）未満の間は移動倍率を `1 - amount / Immobile At` 以下に抑え、`Immobile At` 以上で移動とジャンプを `0` にします。
- もがき操作で `Recover Amount`（既定 `2`）ずつ減ります。VR では左右の手の素早い方向反転、デスクトップでは移動キーの新規入力でカウントされます（時間経過では減りません）。
- `Animator` を指定すると、全端末で値更新時に float `Amount`（`amount / 255`）と bool `Immobile`（`amount >= Immobile At`）を設定します。両パラメーターを Animator に用意してください。
- `_Lock()` は `amount` に関わらずリスポーンまたは `_Reset()` まで移動・ジャンプを停止します。ロック中はもがいても減らず、同期や `Animator` にも影響しません（窓口から呼んだ場合もまとめ役へ転送します）。

## 速度のイベント（SendCustomEvent 対応）

窓口またはまとめ役へ `SendCustomEvent` でイベント名を送ると、移動速度を倍率（`1` = 元の速度、`0.5` = 半分、`0` = 移動不可）で変更できます。

| イベント | 内容 |
| --- | --- |
| `SetSpeed` | 倍率を `Set Ratio` に設定 |
| `AddSpeed` | 倍率を `Step Ratio` だけ増加 |
| `SubtractSpeed` | 倍率を `Step Ratio` だけ減少 |
| `ResetSpeed` | 倍率を `Default Ratio` に戻し、範囲外の蓄積も破棄 |

- 適用時は `Min Ratio`〜`Max Ratio` に収めますが、増減による範囲外の値も内部に保持します。そのため `SubtractSpeed` と `AddSpeed` を対で呼べば、何重に重なっても元に戻ります。倍率が `1` になると自動で `Release(this)` します。
- `Core` と `Channel` を設定し `Core` の `Receivers` へ登録すると、ローカルプレイヤーの装着で `SetSpeed`、解除で `ResetSpeed` を実行します。`Core` の `Network Event Target` は `Self` のままにしてください。対で増減を送る仕組みとは窓口を分けることを推奨します。

## リスポーン時の挙動

ローカルプレイヤーがリスポーンすると、まとめ役は登録中の全 holder を外して元の値を復元し、`_Reset()` で `locked` と `amount` を `0` に戻します。

- **スクリプトから直接 `Hold(holder, ...)` で登録した制限**: リスポーン時にまとめ役側で全 holder が解除されます。解除を維持するには呼び出し側がリスポーン後に再び `Hold` しないようにしてください（通常の解除には `Release(holder)` / `ReleaseAndRestore(holder)` を使います）。
- **速度イベント（`SetSpeed` / `AddSpeed` / `SubtractSpeed`）による減速**: 各インスタンスの速度倍率 `ratio` はリスポーンでリセットされず、リスポーンコールバックの発火順に依存しないよう、有効な各インスタンス（まとめ役・窓口とも）が次フレームに `_ReapplySpeed` で現在の倍率を再適用します。そのため、リスポーン時に `Release(holder)` を呼ぶだけでは `ratio` が変わらず次フレームに同じ減速が再登録されます。リスポーンで減速も解除したい場合は、対象インスタンスの `Default Ratio` を `1` にしたうえで送り手側から `ResetSpeed` を呼び、倍率自体を戻してください（`Core` 連動で `Core` の `Detach On Respawn` が有効な場合は、解除通知により自動で `ResetSpeed` が呼ばれます）。

## 公開 API 一覧

| メンバー | 種別 | 内容 |
| --- | --- | --- |
| `Free` | `const float` | `-1f`。`Hold` で該当項目を変更しない値 |
| `MaxHolders` | `const int` | `16`。登録できる外部 holder の上限数 |
| `amount` | `[UdonSynced] int` | 現在の動きにくさ（`0`〜`255`）。外部からは `GetProgramVariable("amount")` 等で参照 |
| `Resolve(cached)` | `static` | ローカルプレイヤーの `VRCPlayerObject` からまとめ役を取得（未複製時は `null`） |
| `StrongestHold(values, count)` | `static` | `values[0..count)` から `Free`（負値）を除く最小値を返す（全件 `Free` または 0 件なら `Free`） |
| `HeldRatio(values, count)` | `static` | `StrongestHold` と同様。ただし未制限時は `1f` を返す |
| `Hold(holder, move, jump, gravity)` | `void` | 制限を登録・更新（`move`/`jump` は倍率、`gravity` は絶対値。毎フレーム呼び出し可） |
| `Release(holder)` | `void` | `holder` の制限を外し、最後の 1 件ならまとめ役が設定した値のままの項目のみ復元 |
| `ReleaseAndRestore(holder)` | `void` | 上と同じだが、最後の 1 件なら外部変更分も含め全項目を強制復元 |
| `Holds(holder)` | `bool` | `holder` が現在制限を掛けているか |
| `BaseWalk()` / `BaseRun()` | `float` | 制限前の歩く・走る速度（未制限時は現在値） |
| `BaseGravity()` | `float` | 元の重力。`0.01f` 未満だった場合は `fallbackGravity` を返す |
| `HeldMove()` / `HeldJump()` | `float` | 現在要求中の移動・ジャンプ倍率の最小値（未制限時は `1f`。外部上書き後の実速度ではない） |
| `GetRatio()` | `float` | クランプ後の現在倍率（動きにくさによる減速は含まない） |
| `SetSpeed()` / `AddSpeed()` / `SubtractSpeed()` / `ResetSpeed()` | `void` | `SendCustomEvent` 用の速度変更メソッド |
| `_Add(int delta)` | `void` | 動きにくさを増減（まとめ役かつ有効時のみ動作。`immobileAt` 変更時は `_Add(0)` を呼ぶ） |
| `_Lock()` | `void` | リスポーンまたは `_Reset()` まで移動・ジャンプを停止（窓口から呼んでもまとめ役へ転送） |
| `_Reset()` | `void` | 動きにくさを `0` に戻し `_Lock()` を解除 |
| `OnBoneAttach()` / `OnBoneDetach()` | `void` | `RestraintCore` からの装着・解除通知を受けて速度制限を更新 |

## 設定項目

### まとめ役の設定（窓口では未使用）

- **Fallback Gravity**: 元の重力が `0.01f` 未満だったときに解除で戻す重力（既定 `1`）

### 速度の倍率

- **Default Ratio**: 基準倍率（既定 `1`）。初期値および `ResetSpeed` 時の値
- **Set Ratio**: `SetSpeed` で設定する倍率（既定 `0.5`）
- **Step Ratio**: `AddSpeed` / `SubtractSpeed` の増減幅（既定 `0.25`）
- **Min Ratio / Max Ratio**: 適用する倍率の下限と上限（既定 `0` / `1`）

### RestraintCore（任意）

- **Core**: 連動する `RestraintCore`（空なら反応しない）
- **Channel**: 反応する装着元 ID（既定 `-1` = すべてに反応）

### 動きにくさ（まとめ役のみ使用）

- **Immobile At**: この値以上で移動とジャンプが停止（既定 `32`、1 以上にクランプ）
- **Recover Amount**: もがき 1 回で減る量（既定 `2`）
- **Animator**: `Amount`（float）と `Immobile`（bool）を出力する `Animator`

## 注意

- GameObject とコンポーネントは有効のままにしてください。無効化すると自身の制限枠を外し、再有効化時に保持していた倍率と動きにくさで掛け直します。
- **無効時や窓口での `_Reset()` に注意**: まとめ役が無効または非アクティブな間に `_Lock()` を呼ぶとロック状態が保持され、再有効化時に有効になります。ただし、無効時に `_Reset()` を呼ぶとロックだけ解除され、`_Add(-255)` が早期終了するため `amount` は `0` に戻りません。動きにくさも戻すには、まとめ役が有効な状態で `_Reset()` を呼んでください。また、窓口に対して `_Reset()` を呼んでもまとめ役のロックと動きにくさは解除されません。
