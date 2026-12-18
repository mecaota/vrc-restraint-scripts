# PlayerBoneConstraint

## 概要

`RestraintCore` に装着されたプレイヤーのボーンへ、この GameObject を追従させる追従器です（VRC Position Constraint のプレイヤー版）。

「誰に装着されているか」は Core が同期・管理します。このコンポーネントは Core の `OnBoneAttach` / `OnBoneDetach` を受けて追従を開始・停止します。Core の `Receivers` に登録するか、Core と同じ GameObject に置いてください。非アクティブ中にイベントを取りこぼしても、再有効化時と毎フレームの状態確認で Core に追いつきます。

1 つの Core に部位ごとの追従器を複数ぶら下げる用途にも、Core と同居して装着ボーンへ装飾を合わせる用途にも使えます。

## 設定項目

### コア

- **Core**: 装着状態を持つ `RestraintCore`。未設定なら同じ GameObject → 親 の順で自動取得します
- **Use Core Bone**: ON なら Core が装着したボーン、OFF なら下の `Target Bone` に追従します（既定 `false`）
- **Channel**: 反応する装着元 ID（既定 `-1` = すべての装着元に反応）

### ターゲット設定

- **Target Bone**: 追従するボーン（`Use Core Bone` が OFF のとき使用、既定 `Hips`）

### 追従設定

- **Follow Strength**: 追従の強さ（既定 `1`、`[Range]` クランプなし）。通常は `0`〜`1` で指定します。装着直後は、有効なボーン姿勢が取れる最初のフレームで強さ `1` のスナップを行います
- **Follow Position / Position Offset**: 位置を追従するか、およびボーン座標系のオフセット（既定 `true` / `(0, 0, 0)`）
- **Follow Rotation / Rotation Offset**: 回転を追従するか、およびオイラー角オフセット（既定 `false` / `(0, 0, 0)`）。OFF なら回転は変更しません
- **Follow Scale / Scale Offset / Reference Eye Height**: アバターの身長倍率に応じてスケールを追従するか（既定 `false` / `(1, 1, 1)` / `2`）。目線の高さが `Reference Eye Height`（m）のとき `Scale Offset` が等倍で適用されます

### 解除

- **Reset On Detach**: 追従中に解除または非アクティブ化されたとき、初期のローカル位置・回転・スケールへ戻します（既定 `true`）。未追従のまま解除や無効化されても位置などは変えません

## 公開メソッド・読み取り

- `OnBoneAttach()` / `OnBoneDetach()`: Core からの装着・解除通知を受け取り `Resync()` を呼び出します
- `Resync()`: Core の状態と `channel` の一致を確認し直し、追従の開始・停止を切り替えます
- `targetPlayerId`: 追従中のプレイヤー ID（`-1` = 未追従、Core の読み取り用ミラー）
- `IsAttached()`: 追従中かつ対象プレイヤーが在室中なら `true`

## 派生クラス向けフック

`protected virtual void UpdateConstraint(VRCPlayerApi)` を override して追従処理を差し替えられます。`OnFollowStarted()` / `OnFollowStopped()` フックに加え、`ResolveBone()` で実際の追従ボーン、`snapPending` で初回スナップ待ちかを参照でき、ボーン姿勢を取得できなかったフレームでは `poseMissed = true` を立てて初回スナップを持ち越せます。
