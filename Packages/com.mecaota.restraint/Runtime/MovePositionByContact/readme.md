# MovePositionByContact

## 概要

接触（トリガー / コリジョン / パーティクル）したプレイヤーの、このオブジェクトに最も近い主要ボーンへ、空いている `RestraintCore` を装着します。

接触イベントは各クライアントで発火しますが、装着処理は接触した本人のクライアント（`player.isLocal`）のみが実行し、`RestraintCore` の同期によって全員へ共有されます。GameObject のアクティブ状態は変更しません。

`RestraintCore` および追従器（`PlayerBoneConstraint` や `PlayerRestraintConstraint` など）と組み合わせて使います。

## 設定項目

### Core 設定

- **Cores**: 装着先の `RestraintCore` 配列。空のままにすると、`Start()` 時に `GetComponentsInChildren<RestraintCore>()` で自身とアクティブな子オブジェクトから自動収集します（非アクティブな子は対象外）。先頭から順に探し、最初に `targetPlayerId < 0` かつ装着に成功した Core を使用します。
- **Channel**: 装着時に `RestraintCore` へ記録する装着元 ID（既定 `0`）。
