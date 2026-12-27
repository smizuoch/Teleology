# Teleology 0.13.0 検証ブランチ

**配布判定は保留。** このブランチには動作検証中の変更を含む。元の 0.13.0 は 7191b0a で保存。既存のレポート、Tests/Verification013.tsv と過去の試験原本は当時の内容を維持している。ここでは Unity 6000.0.67f1、VRC Worlds SDK 3.11.0-beta.3、Windows x64、Built-in、DX11、Linear での検査と別途行った独立試験を区別する。

## 修正と回帰試験

|対象|配布時の再現|検証ブランチの確認|
|---|---|---|
|実機表|8.245/8.5 が 0.97 未満と判定される。欠測時に推奨表示が残る|十進数で厳密な不等号を維持。対照不足は保留し、Unchanged は記録だけに使用。独立境界試験 143/177 → 177/177|
|未知シェーダー|外部 include を差し替えても instanceID や _Time への依存の追加を見落とす|依存を再帰的に検査し、不明なものを保持。大文字の SHADOWCASTER も判定。Unity 11/13 → 13/13、独立 84/84|
|一時シーン|加算シーンが既にアクティブな場合に SetActiveScene が false を返し照明検査が停止|選択状態で成否を確認。照明 5 経路と粒子プレビューを再試験|
|Auto の検査入力|動的バッチング可能な小メッシュではオブジェクトの原点に依存する描画に最大 44/255 の差|行列の検査に同じ外形の 18×18 分割面を使用。旧 6 頂点の入力も別途再試験し、最大 44/255 で引き続き棄却。画質閾値の変更なし|
|照明共有の精度|合成 RGBA16F で Linear 21、Gamma 8 画素差|照明座標を範囲内に制限し、斜め法線で通常計算に戻す。変換描画の各 98 条件で 16F と 32F の差 0。アトラス参照が増える条件があり、実機負荷の確認まで保留|
|Light Probe|赤青 16 点を実ベイク。合成 VRCLV の範囲外でプローブ受光する代理が黒くなる|Moving、Resident、Expansion の Pass に ForwardBase を指定。5 方式で 273 組を比較し、独立の拡散光参照との照合 60/60、タグ前後の不変 213 組。個別の鏡面参照、実機と SDK の全条件は未確認|

## 既知の制限

- 任意の Screen Skip は、壁を描画距離で消した際に背後を隠し続ける。毎フレーム確認する試作では画像が戻るが、距離取得が 900 フレーム中 1 回から 899 回に増え既存検査に不合格。試作は取り込んでいない。既定の追加 Udon は 0。
- 標準メッシュ粒子の試作は保存後の MaterialPropertyBlock 保護で停止したため、現行の安全判定を維持。GPV の合成対照で最大 1 階調、9 画素の差が残り、既定オフを維持。
- Worlds SDK のパネルを開いた状態で空シーンを作成し元に戻すと、Teleology の処理を呼ばない対照でも CreateValidationsGUI で IndexOutOfRangeException が 2 件発生した。SDK 3.11.0-beta.3 ではシーン配列が空の時に先頭要素を参照する。パネルを閉じた対照は 0 件。同じ状態で Image、Motion、Expansion、Light、GPV、Auto、Evolution を再実行し、エラー・例外 0 件を確認。テスト後に SDK パネルを開いてビルドする。SDK のソースは変更していない。
- SDK ビルド中に依存が変化すると監査が SCENE_CHANGED になる。コールバック受信数だけで収録済みとは判断できない。
- Native Indirect Lab は Unity Editor 限定。441 個中、視錐台で 289、Hi-Z で 259。直接・間接の通常 4 モードで差 0。診断用の差を検出し、リソース解放を確認。
- HMD とクライアントの同条件反復データは不足。VRChat の画質保証・速度改善を表明できない。実ワールドと個別ログはこのリポジトリに含めていない。

## 再現

クリーンな作業コピーで、元の unitypackage を入力し未使用の出力名を指定する。元の SHA-256 を検査し、元の GUID とメタデータを維持する。gzip ヘッダーにファイル名を入れない。変更アセットに新しい日時を記録する。Unity の完了イベントだけで判断せず、106 件の GUID、実ファイル、再コンパイル後の DLL で ProbeGrid と WithIncludes を確認する。Expansion.shader は Unity が GLES 除外を追記する場合がある。

```text
python Tests/BuildVerification013.py <original.unitypackage> <verification.unitypackage>
python Tests/RunChecks013.py --csc <csc.dll>
python Tests/RunGeometry013.py <original.zip> --csc <csc.dll>
bash Tests/RunTranslated013.sh <CGIncludes> <Packages> <output>
python Tests/RunAdditional013.py --csc <csc.dll> --managed <Editor/Data/Managed> --gpv <Packages/red.sim.particlevolumes> --variants <output/variants> --mesh-out <new.bin>
```

最終変更後に独立 21 組、追加 11 組、同版のジオメトリ回帰を再実行した。0.12.0 の復元比較、全シェーダーの全条件や最終クライアントの証明は含まない。変換描画は Windows 上の Unity DX11 実行とは別の検証環境を使う。
