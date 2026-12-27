# Teleology 0.13.0 の検証記録

現在の検証結果、24件の実装範囲、30件の未完了試験は [Release013.md](Release013.md) を参照してください。以下は前版までの記録です。

# Teleology 0.12.0 の検証記録

Unity Editor、SDK のビルド、VRChat クライアント、HMD での実行は未確認です。実際の FPS や GRD との優劣に関する測定値はありません。

配布名、メニュー、アセットのパス、名前空間、シェーダー識別子とキャッシュは Teleology に統一しています。
0.11 以前の記録は改名前の実装に対する検証結果です。現在のパッケージで実行できる手順は新しいパスで記載しています。

改名後に全 16 組と追加 4 組を再実行しました。追加検査は任意の TeleologyVisibility のロジック（模擬カメラ）、シェーダー分類、標準材質とメッシュ粒子です。記録は TeleologyChecks.txt にあります。メニュー 17 件、シェーダー名 14 件、ローカルの include 31 か所を照合しました。Unity 本体での描画テストは含みません。

## 0.12.0 実行時最適化版

実行時の変更、前回版との描画バッファ・生成メッシュ比較、処理回数と限界については [Runtime.md](Runtime.md) を参照してください。今回再実行した描画テストの結果を更新しました。以下には過去の版の測定も含みます。

## 0.12.0 高速化版

高速化版でも 16 組と追加 4 組を再実行し、既存の記録と一致しました。前回の修正版との比較、個別の計算時間、シェーダーの検査範囲と限界、比較手順は [Performance.md](Performance.md) にまとめました。

## 0.12.0 修正版の回帰検査

既存の 16 組と追加 4 組を再実行し、全組が通過しました。前者は Suite012.txt、後者は TeleologyChecks.txt で結果を確認できます。下表に今回の追加検査と、修正前に再現できた問題を記載します。下の旧版セクションと画像・JSON の過去ログは当時の記録です。

| 対象 | 検査と結果 |
|---|---|
| シーンと参照 | 保存失敗、他シーンへの切替、出力先の衝突、再読込後の差を含む 19 ケースと、解析時のシーン・依存関係の確認 6 ケースを模擬。循環する SerializeReference、異なるコンポーネント内で同じ参照 ID を持つデータ、静的バッチからの連鎖的な除外も確認 |
| 画像の比較 | SDQualityTests.cs の 22 項目が通過。左右の組、片目の深度差、偶数個の時間の中央値、不正なバッファを検査。別の模擬試験で読戻し異常と正常な画素がマーカーに一致する場合を含む 21 件を検査 |
| 未登録シェーダー | 模擬 Editor の 73 項目が通過。追加の合成設定、頂点投影後の変形、インクルード内の特殊処理を含む。API の返却データは合成したもの |
| 空間分割と遮蔽 | 分割は乱択 250 回。Hi-Z は 500,980 本で検査し、同梱アトラスに差なし。固定壁は独立した 405,760 本で誤除外 0 |
| 片面の壁 | 背面およびカメラ近接の合成条件で、Live Depth が遮蔽ありとした領域が修正前の各 1,600 セルから 0 へ。表側では 1,600 セルを維持。Layer Mask と Live Depth の 97,536 本の検査線で誤除外 0 |
| 粒子・照明・霧 | 横長画面の上端に一部だけ見える粒子を復元。4 個のプローブを使った検査で、全個体が 0.125 を返す状態から個別に 0.125、0.25、0.375、0.5 を返すことを確認。Unlit の頂点フォグも検査 |
| Screen Skip | 任意の Udon テンプレートを模擬カメラで 66 シナリオ、152 項目検査。片目の向きが 0.11 rad 異なる場合と壁の描画距離が 1 m の場合に表示を維持。座標が範囲外なら GPU 要求を発行しない |
| ビューア | 探索ログの読込、親子移動、フィルター、途中・不正データを確認。シェーダー集計では、遅く完了した古い読込や破棄後の結果が表示に戻る不具合を修正し、成功・失敗の両方を模擬 |

Editor の全 C# を UnityEngine.Modules 6000.0.67 と代替の UnityEditor 2020.2.2.1 参照でコンパイルしました。SDQualityTests.cs は同じ参照 DLL と SDQuality.cs、SDPrecision.cs、SDAutoSearch.cs、SDTrialPolicy.cs を用い、UNITY_EDITOR と UNITY_6000_0_OR_NEWER を定義して .NET 8 で実行しました。追加のシーン・参照・読戻し試験では、配布ソースの該当処理を取り出した検証用コードを使用しました。

シェーダー検査には Shaderc と Mesa llvmpipe を使いました。186 構成、計 454 ステージの比較と VRCLV 関連の 306 ステージのコンパイルを実施しました。検査範囲には重複があります。Unity マクロと GPU リソースの一部を模擬し、一部のフラグメント処理は計算シェーダーとして検査しました。実際の Unity 6 Editor、Unity でのシーン保存、Direct3D 11、UdonSharp 変換、VRChat と HMD での動作は未確認です。

## 0.12.0 の実行結果

テストは全 16 組が通過しました。UnityEngine.Modules 6000.0.67、UnityTechnologies.UnityEditor 2020.2.2.1 の代替参照、.NET Standard 2.1、Roslyn 4.8.0 を使い、Editor 以下の C# 54 本をまとめてコンパイルしました。実際の Unity 6 Editor への取り込み、ゲーム画面、VRChat SDK、HMD、実機時間は未検証です。

| 対象 | 確認できた範囲 | 記録 |
|---|---|---|
| 配置式の進化 | 合成 48 シーンで 54 件の新規配置。27 シーンで旧方式より推定削減量が増え、19 シーンで第 1 世代を上回った。16 ブロックで既知の最適値に到達。別の試験で異なる分割案同士を組み合わせて推定削減量 230 → 330 | SDLayoutEvolution-result.txt |
| 学習と探索 | 2,081 組の試行で 285 件の交配。反対の評価信号を与えた 24 組すべてで探索が変化。履歴再読込後は 21 組で最初の子候補が変化。試行上限、重複、適格な親、探索の早期停止の反例も確認 | SDSearchLoop-result.txt |
| ベイズ線形回帰・探索操作の選択 | 4,618 項目で独立計算と比較。履歴の上限、破損、古い観測の減衰、途中で有利な操作が切り替わる状況を検査 | SDSurrogate-result.txt |
| 単体メッシュ | 合成 64 メッシュ中 50 件で追加の格納順探索が採用された。64 / 128 バイトの読込ライン推定合計 2,376,677 → 2,085,253。両方の幅で個別に悪化がないこと、インデックスから参照する頂点、三角形順を照合 | SDVertexSearch-result.txt |
| 最終確認専用の視点 | 撮影を模擬して左右・各確認回の色、HDR、深度の異常を注入。153 項目で棄却・停止を確認 | SDHoldout-result.txt |
| 探索と保存の結合 | 模擬 16 案で 592 式を評価。異常を入れた 4・7・11 番を棄却。上位の 5 番を最終検査で故意に保留し 6 番へ。探索とログ出力、実ファイルの書換え、機器変更と破損・消去を検査。測定値、機器情報と最終検査の信号は模擬値 | SDIntegration-result.txt、Example012.tsv |
| 旧機能 | 0.11 の 10 組を再実行。容量、費用、既存の判定、可視性、単体、分割、計測、HDR の回帰テスト | Suite012.txt |

コストの推定値や合成の時間差から実際の速度改善率は求められません。サンプルで選ばれた 6 番の比率はテスト用の仮定に依存します。各試行で有効な変更を行わなかった機能がある場合、提案した機能の集合と実際に変更した機能の集合が異なります。

### 再実行

展開したルートで Python 3、.NET 8 SDK の環境から `python Tests/RunChecks012.py` を実行します。16 組を個別コンパイルし、出力とサンプル TSV を同梱の記録と照合します。配布時は .NET 8.0.15 と個別の Roslyn のパスを指定しました。ロケール・ランタイムにより浮動小数の表記が変わる場合は差を確認してください。テストファイルは Unity の Assets に入れません。

Teleology-0.12.0-evolution.html は Chromium 133 で合成サンプルの 16 行、フィルター、親子の参照、完了前の記録と不正なファイルの扱い、UTF-8 BOM、320〜1,300 px の 7 通りの画面幅を検査しました。ビューアから外部へのリクエストは検出されませんでした。

### 実際の Unity プロジェクトでの確認箇所

保存したシーン 1 つを開き、Tools → Teleology → Run Evolution Test で専用シーンを作成できます。テストは学習履歴を更新しません。終了時に元のシーンが開きます。Test.txt と Build.txt を参照してください。採用案がないときも理由を記録します。実際のワールドでは同じ場所と条件で元と複製を比較し、両眼・鏡・移動物・時間依存の表現を確認してください。比較用のカメラは XR の投影や VRChat のミラーを再現しません。

以下は旧版の検証記録です。

## 0.11 の検証範囲

全 Editor C# を UnityEngine.Modules 6000.0.67、UnityEditor 2020.2.2.1 の代替参照、.NET Standard 2.1、Roslyn 4.8.0 でコンパイルしました。Unity 6 Editor 本体での動作、Frame Timing Manager の実測、Unity の HDR 読み戻し、Prefab とシーンの保存・復元、SDK ビルド、VRChat クライアントと HMD は未確認です。

### 実行した検査

| 試験 | 結果 | 同梱ログ |
|---|---|---|
| シーン全体の予算配分 | 小規模な乱択 750 ケースで全列挙と一致。65,536 通りの対照例も検査。大規模例では 2,048 群、12,288 候補から 64 MiB 以内の異なる 6 案を取得 | SDPortfolio-result.txt |
| 配置費用 | 120 組から作った 2,740 配置を独立再集計。予算により採用群が 3 → 2 → 1 → 0 と変化。画素負荷、CPU と GPU の重み、検証視点、同一対象の競合を確認 | SDLayoutCosts-result.txt |
| 建築分割 | 9 種の軸・区画数、16/32 bit 境界、三角形の保存、再計算と次善案を検査。8,192 面の例では重みを変えると 4 → 2 → 4 区画に変化し、第一候補の検証で失敗すると 3 区画を採用 | SDSplit-result.txt |
| 測定の判定 | 合成 CPU/GPU 計測値による 1,115 項目。サンプル不足、表示待ち、重複、変動がある状態を含む | SDTiming-result.txt |
| Editor の測定ライフサイクル | API を模擬した 31 件。連続計測、停止、古い測定結果の失効、A と B の分離、API 非対応時の処理 | SDTimingWindow-result.txt |
| 機能の組合せと時間判定 | 8,192 通りの設定から 27,941 案を作成。模擬計測 500 組を独立計算と比較。1 ms と 5 ms が混ざる候補が元の 1 ms を上回る反例、無効値、外れ値も検査 | SDTrialPolicy-result.txt |
| HDR 比較 | 16 bit 浮動小数点の全 65,536 ビットパターンを含む 131,078 件。CPU バッファでの比較。無限大・NaN を拒否し、正負のゼロは同一視 | SDPrecision-result.txt |
| 旧版の回帰試験 | 単体メッシュ、旧配置の比較計算、遮蔽の CPU 検査を再実行 | SDMesh-result.txt、SDAutoSearch-result.txt、SDOccTests-result.txt |

### 再実行

ZIP を展開し、.NET 8 SDK と Python 3 を用意してルートで `python Tests/RunChecks011.py` を実行します。テスト用の 10 本のプログラムを一時ディレクトリでコンパイルし、実行結果をログと比較します。配布前の実行は .NET 8.0.15 と個別の Roslyn コンパイラーを指定しました。Unity では `Tools → Teleology → Run Auto Test` を実行すると未登録材質、固定物の統合、単体メッシュを含む専用シーンを生成します。こちらは今回の環境では未実行です。

旧版のソフトウェア描画結果は当時の試験記録です。0.11 では実行時シェーダーや Udon のソースを更新していません。全体の最適性は生成した候補内の推定費用に限ります。実行時の常時監視、VRChat 内での自動負荷追従、CPU・GPU の機種別の実機性能データは含みません。

## 0.10 の自動最適化

| 試験 | 条件と結果 | 記録 |
|---|---|---|
| 配置と採否 | 39,068 アサーション。乱択 160 例、合計 25,646 個のうち 79 例で統合、81 例で元の配置を採用。画質のしきい値、保留、深度差、不正入力と時間増の判定を含む | SDAutoSearch-result.txt |
| 単体と分割 | 803 項目。頂点の全ストリーム、インデックス、三角形、向き、境界、縮退、メモリ量と読み取り順を確認。平面 8,192 面を欠落なく 4 分割 | SDMesh-result.txt |
| 単体の画像 | 独自の GL シェーダー、溝付きトーラス 32,768 面、2 系統の頂点データ。12 方向 × 2 サイズで正確な経路の RGBA32F と深度がバイト単位で一致 | SDMesh-render.json |
| 遠景の反例 | 26,400 面の簡略版では高さ 30 px の 12 視点で、対象の合計 5,371 画素中 2,972 画素に変化。うち輪郭の変化は 2 画素。既定で無効 | SDMesh-render.json |
| 未登録材質 | 62 件の模擬 Editor API 検査。独自 ShaderLab の 8 ステージを変換し、個別描画と一括描画の比較 6 組、単眼と両眼で計 9 枚、色と深度の最大差 0 | SDShaderTests.cs、SDShaderResults.json |
| 遮蔽用矩形 | 三角形への内包を 9,983 件、遮蔽を確認した範囲 6,340 個を検査。独立に選んだ計 405,760 線分で矩形外への逸脱 0。片面・折れ・欠落・無効値・分離した辺も検査 | SDOccTests-result.txt |
| 左右の保護 | Cutout 52 ケース、両眼を組にした GPU Expansion 8 ケース。片目だけ見える状態、移動、回転、鏡、カメラの分岐を含む | SDOccRender-result.json |
| 遮蔽対応の標準 Unlit | 2 種、霧 4 条件、48 組、計 72 枚。変換した材質に元の頂点フォグを適用して色と深度の最大差 0。別に 16 件の遮蔽を確認 | SDOccUnlit-result.json |

配置のコストは描画提出の固定費と頂点数による推定値です。例えば 16 室の合成テストで 4,096 個を 16 群にしたのは配置計算の出力です。実際に Unity が発行したドロー数や FPS の測定は含みません。

全 Editor C# を .NET Standard 2.1、Unity 6000.0.67 系のエンジン参照と UnityEditor 2020.2.2.1 の代替参照でコンパイルしました。新しい ShaderData API は実行時に利用可否を調べます。SDDepth.shader は Unity の CGIncludes と glslang で頂点・フラグメントを変換しました。ソフトウェア描画は Mesa llvmpipe です。Unity 側の実際のコンパイル、VRChat によるシェーダーの除去、シーン複製・保存・復元、実際の Unity カメラでの採否、一括描画の成立はこの試験の範囲外です。旧版の機能については標準・カスタム材質、透明、動的追従、VRCLV、Hi-Z、GPU Expansion、間接描画の対照実験などを再実行しました。

### 再現方法

- Unity 環境では Windows x64、DX11、Built-in で保存済みシーンを 1 つ開き、Tools → Teleology → Run Auto Test を選びます。このコマンドは今回の環境では未実行です。専用サンプルの元メッシュと元材質を確認し、最終シーンで 6 頂点から 4 頂点、32 bit から 16 bit、未登録の同一材質 4 個の Instancing 有効化を確認します。実際のバッチングは Frame Debugger で別に確認してください。
- C# 単体試験は .NET 8 のコンソールプロジェクトごとに表のファイルを一緒にコンパイルし、UNITY_EDITOR と UNITY_6000_0_OR_NEWER を定義します。Editor 内のソースは Assets/Teleology/Editor の直下、試験コードは Tests 内です。Tests は Unity の Assets フォルダーに入れません。
- Python 試験は ZIP のルートから実行します。SDMeshRender.py は SDMeshFixture に渡した出力パスを指定します。SDOccRender.py、SDOccUnlit.py には Unity 6000.0.67f1 の CGIncludes フォルダーを指定してください。SDShaderVariants.py では第 2 引数に作業ディレクトリも指定します。glslangValidator、SPIRV-Cross、numpy、moderngl と EGL を使用しました。画像試験のシェーダー変換と描画条件は各スクリプトにあります。

| 実行する試験 | 一緒にコンパイルするソース | 補足 |
|---|---|---|
| SDAutoSearchTests.cs | Spatial.cs、SDAutoSearch.cs | 配置と採否 |
| SDMeshTests.cs | SDMeshCore.cs、SDMeshPartition.cs | 単体と分割 |
| SDMeshFixture.cs | SDMeshCore.cs | 第 1 引数に出力用 .bin のパス |
| SDOccTests.cs | SDOccMath.cs | 遮蔽計算 |
| SDShaderTests.cs | SDShaderAnalysis.cs、SDShaderRules.cs、ShaderCatalog.cs | SD_SHADER_TEST も定義し、SDShaderVariants.py の作業ディレクトリを指定 |

## 0.9 のシェーダー互換性

### 名前と変換条件

- Unity 標準 14 件、TextMeshPro 2 件、VRChat SDK 6 件を照合。全 22 件の内部名が各ソースに一意に一致しました。TMP は Unity 6.0 系の Essential Resources を使っています。モバイル向け SDK のリスト掲載状況を参考に記録していますが、今回の対象は Windows です。
- カスタムの公開 19 リポジトリから 130 ファイルを取得し、隠しパスや生成用の定義を含む 120 件を照合。コミット、各 URL、SHA-256 は custom-sources-result.json に記録しました。旧 Arktoon は原本を確認できず公開フォークを参照しています。ライセンスやバージョンを問わず全製品を使用できるという意味ではありません。
- ShaderCatalogTests.cs で 142 件の名前とルールについて 296 項目を確認。標準 4 件とカスタム 26 件を元のシェーダーでのメッシュインスタンシング候補としました。任意の名前、似た名前、ロック済みの名前、特殊なキーワードも検査しました。
- NativeMaterialsTests.cs のモックで 118 項目に合格。材質の複製、対応パス、粒子用頂点ストリーム、未対応条件、失敗時の復帰、再読込時の異常を確認しました。
- C# 全体は Unity 6000.0.67 系のエンジン参照と UnityEditor 2020.2.2.1 の代替参照による .NET Standard 2.1 コンパイルで確認しました。Unity 6 Editor 本体でのコンパイル、シーンの保存と再読込、プレハブ、実際のインスペクター、アップロード時のロックやシェーダーのストリッピングは未検証です。

### ソフトウェア描画

Unity CGIncludes、glslang、SPIRV-Cross と Mesa llvmpipe を使用し、96 × 96 の RGBA32F と深度を比較しました。描画順・パス・設定・バッチと左右の視点はテスト側で指定しています。ドロー回数の変化はテストで指定した条件です。Unity が実際にグループ化する数、VRChat のフレーム時間や両眼の見え方は測定していません。

| 対象 | 実行した比較 | 結果 |
|---|---|---|
| Unlit/Transparent と Cutout | 標準と新シェーダーで 128 組、計 192 枚。単眼と SPI、透明の重なり、UV、霧、しきい値、壁、Hi-Z など | 色・深度の最大差 0 |
| SDK MatCap Lit | 6 個を個別に描画する場合とまとめた場合を比較。光源の可視性が共通の 32 組、計 48 枚 | 色・深度の最大差 0 |
| SDK MatCap Lit の反例 | オブジェクトごとにベイク済みの遮蔽を変更 | 最大色差は単眼で約 0.105、SPI で約 0.104。ベイク済みプローブがある環境などでは変更しない条件を追加 |
| VRM10/MToon10 | Built-in の ForwardBase で 3 物体の個別描画と一括描画を比較。単眼と SPI × 通常と Cutout の 4 組、計 6 枚 | 色・深度の最大差 0 |

MToon の検証では UTF-8 BOM、インクルードの記法、エントリーポイント名、VFACE の表現を変換ツール向けに調整しました。材質・照明や輪郭をすべて比較したものではありません。lilToon では glslang がグローバル変数への書き込みを受け付けず、簡略化した Lite の試行でも SPIRV-Cross の変換が完了しませんでした。このため lilToon の画像一致は未確認です。Poiyomi、Mochie、orels1 なども公開ソースの照合までです。

### 再検査

展開先のルートで実行します。下記変数には Unity 組み込みシェーダーの展開先、SDK Base 3.11.0-beta.3、TMP Essential Resources の unitypackage、UniVRM のコミット 0c9d3359e661af860938ec250eec79a0ac92df46 の Packages/VRM10/MToon10/Shaders を指定します。外部製品のソースは新たに同梱していません。

```sh
python Tests/shader_inventory.py "$UNITY_SHADERS" "$SDK_BASE" "$TMP_PACKAGE"
python Tests/custom_sources.py
python Tests/transparent_render.py "$UNITY_SHADERS/CGIncludes"
python Tests/native_render.py "$UNITY_SHADERS/CGIncludes" "$SDK_BASE"
python Tests/mtoon_render.py "$UNITY_SHADERS/CGIncludes" "$MTOON"
python Tests/shader_guide.py
```

前半の 2 つは Python 標準ライブラリのみで動きます。custom_sources.py は指定の公開ソースを取得します。3 つの描画テストの依存は下記の粒子描画と同じです。各 C# 単体テストはファイル冒頭のコメントに沿って別々にコンパイルします。対応表は生成した HTML 内の JavaScript を Node の簡易 DOM で実行し、検索、分類、コピー、使用数の読み込み、壊れた入力を確認しました。実ブラウザーでの表示は未検証です。

## 0.8 の GPU Particle Volumes 対応

[RED_SIM の公式配布版 1.1.0](https://github.com/REDSIM/GPUParticleVolumes/releases/tag/v.1.1.0) と [対応するソース](https://github.com/REDSIM/GPUParticleVolumes/tree/71c9486ac38b2ae9793ee66a42bff4479d2b82bd) を確認しました。比較用 ZIP の SHA-256 は `3724cec38a667755e5d00c1fa11722c844235aaf7a2076d049d4b5abc619a981` です。両配布経路で通常と加算のシェーダーは改行等を正規化すると一致しました。照明用の LightVolumes.cginc は同梱済みの VRCLV 3.0.1 と改行を除き一致しました。

### 変換と描画結果

| 検証項目 | 結果 |
|---|---|
| メッシュ変換 | 公式 Dust_10000.asset のバッファを読み、40,000 頂点と 60,000 インデックスを 10,000 点と 10,000 インデックスに変換。全シードと順序、境界の維持を検査 |
| バッファ容量 | 公式の頂点とインデックスで 600,000 → 140,000 バイト。約 76.7% 削減。テクスチャやアセットの管理領域、配布ファイルサイズは含まない |
| 異常入力 | モックを使う .NET 8 テストで正常系 8 件、異常系 31 件に合格。16 / 32 ビットの境界、不正インデックス、粒子内の不一致、NaN などを確認 |
| 公式材質・メッシュ・テクスチャの比較 | Dust と Glowing Particles で各 4 条件、両眼 512 × 512。全 4,194,304 画素、うち粒子が映った 675,956 画素。RGBA32F の最大差 0 |
| 合成入力による比較 | 16 プログラム、計 40 ステージ、192 組で 384 回描画。6,179,328 画素中、描画範囲の差 0。加算と受光を併用したケースで 9 画素に最大 1 階調の差。浮動小数点の最大絶対差は約 1.43 × 10⁻⁵ |
| 壁と Hi-Z | 24 構成 72 ステージ。328 組で 656 回描画。非遮蔽時の出力または全遮蔽時の空画像と比較し、18,874,368 画素で想定外の差 0。壁際、片眼、異なるタイル、鏡、撮影カメラ、平行投影の扱いを検査 |

テストは GPU Particle Volumes と Teleology の実際の HLSL を glslang と SPIRV-Cross で変換し、Mesa llvmpipe 上で実行しました。Unity のテクスチャインポート、アセット圧縮、シーン複製、Udon VM、実機の DX11 コンパイラや VRChat の描画は対象外です。公式データ比較は、PNG の未圧縮レベル 0、元の材質の数値、視点を中央に置いた 5 m の表示領域とテスト用の照明入力を使います。時刻 1.75 秒と 11.25 秒、照明無効、除外領域追加を比較しました。先頭の粒子は公式の乱数計算がゼロ除算となるため、比較には 1〜9,999 番を使用しています。合成テストでは先頭粒子を揺れとサイズ乱数を切り同じ UV 反転を持つ公式の 4 番と比較しました。

### 処理回数の例

下の表は公式データ比較の標準条件で 1 回描画したときの両眼の合計です。カウンターは変換後のシェーダーにのみ挿入しました。

| 測定項目 | Dust 公式 | Dust 変換 | Glowing 公式 | Glowing 変換 |
|---|---:|---:|---:|---:|
| 頂点シェーダー起動 | 80,108 | 19,998 | 80,108 | 19,998 |
| 表示・除外領域の行列判定 | 80,108 | 6,838 | 80,108 | 5,321 |
| VRCLV アトラス読み取り | 53,488 | 6,838 | 320 | 41 |
| ジオメトリシェーダー起動 | 0 | 19,998 | 0 | 19,998 |

同じ中心を左右から見る合成テストでは、1 粒の VRCLV アトラス読み取りが 8 → 1 回、左右で別のタイルに入る粒子では 8 → 2 回でした。画面外の粒子はマスクと受光の前に除外します。これらはコード上の実行回数です。実際の GPU 時間やメモリ帯域、FPS の改善率とは異なります。透明画素が重なる場合は画素処理が支配的になることがあります。

### 再現方法

ハードウェアでの単眼比較には Tools > Teleology > GPU Particle Volumes の「公式 2 種の画像テストを実行」を追加しました。このテストは公式のメッシュと材質を一時オブジェクトに割り当て、乱数と時間変化の影響を抑えて、受光あり・除外あり・受光なしの各条件を比較します。Manager の代わりにテスト用 PropertyBlock を与えます。画像テスト自体は Unity 未導入のため未実行です。Editor コードは UnityEngine 6000.0.67 と UnityEditor 2020.2.2.1 の参照 DLL でコンパイルしました。

以下は ZIP 展開先で実行します。公式のリリース ZIP を展開したディレクトリを GPV とします。Git LFS のポインターだけのソース ZIP にはテクスチャの実データがありません。Python、numpy、moderngl、Pillow、EGL/OpenGL 4.3 と GL_ARB_shader_viewport_layer_array、glslangValidator、spirv-cross を使用します。HTML 再生成には Node.js と pngjs が必要です。

```bash
GPV=/path/to/red.sim.particlevolumes
CG=/path/to/CGIncludes
python Tests/particle_render.py "$CG" "$GPV"
python Tests/particle_occlusion.py "$CG"
python Tests/particle_prefabs.py "$CG" "$GPV" frames
node Tests/particle_preview.js frames
```

結果は particle-result.json、particle-occlusion-result.json、particle-prefabs-result.json に保存しています。比較 HTML は 8 組の両眼の生 RGB 出力を照合し、一致する場合だけ 16 枚を記録します。ブラウザー表示に限りガンマ 2.2 を適用します。画面切り替えは Node 上の模擬 DOM と PNG デコードで全 16 通りを確認しました。実ブラウザーでのレイアウトは未確認です。

メッシュ変換は Tests/ParticleMeshTests.cs と Assets/Teleology/Editor/ParticleMesh.cs を .NET 8、C# 10 以上でコンパイルします。定義するシンボルは PARTICLE_MESH_TEST、UNITY_EDITOR、UNITY_6000_0_OR_NEWER です。実行ファイルの引数に公式の Meshes/Dust_10000.asset を指定すると実バッファの検査も行います。

## 0.7 の拡散光共有

0.6 の標準設定である「両眼で形状を共有」を基準に、同じ三角形・視点・光源で 0.7 の「画質優先で VRCLV 拡散光を共有」と比較しました。実際の Expansion.shader と VRCLV 3.0.1 の受光ライブラリを glslang と SPIRV-Cross で変換し、Mesa llvmpipe で左右 2 層に描画しました。テスト用の計数処理は変換後のコードにのみ加えました。

| 色空間 | 両眼の比較 | 比較した全画素 | 物体が映った画素 | RGBA8 の差分画素 | RGBA32F の最大絶対誤差 |
|---|---:|---:|---:|---:|---:|
| Linear | 98 組 | 3,211,264 | 786,936 | 0 | 1.79 × 10⁻⁷ 以下 |
| Gamma | 98 組 | 3,211,264 | 786,936 | 0 | 2.39 × 10⁻⁷ 以下 |

各 49 場面で個別追従の単色と共有テーブルのテクスチャを検査しました。1 眼 128 × 128 画素です。浮動小数点のままでは Linear の 57,433 画素、Gamma の 37,315 画素に微小な差がありました。各成分を 0〜1 に収めて 255 倍し、整数に丸めると全画素が一致しました。任意の実機、HDR、MSAA、すべての入力での完全一致を保証するものではありません。

### 同一性の判定と実測

最初に最大 12 三角形のまとまりごとに、物体の境界、変換、法線バイアスを考慮して通常ボリュームの優先順位と適用範囲を調べます。補間で参照し得る 3 領域の全 texel と SH の全成分、実行時の光源と加算ボリューム、三角形の法線を検査します。全体で同じと確認できれば拡散光を左右に 1 回の計算で渡します。確認範囲を外れた画素は通常計算へ戻します。頂点 3 点が同じ色という判定や、前フレームの画素の再利用は行いません。

| 代表場面、Linear・単色 | 基準のアトラス読み取り | 画質優先の読み取り | 画質優先の処理 |
|---|---:|---:|---|
| 均一な 1 セルと平面 | 24,576 | 27 | 拡散光を共有 |
| 均一な通常光と加算光 | 49,152 | 54 | 拡散光を共有 |
| 同じ面で 1 texel の値だけを変更 | 24,576 | 24,584 | 選択を共有し、各画素で元の照明を取得 |
| 点光源と影 | 24,576 | 24,576 | 選択を共有し、影を各画素で評価 |
| ボリュームの境界 | 8,664 | 8,664 | 元の照明計算 |

読み取りは両眼合計 8,192 画素を覆う 2 三角形で、頂点・ジオメトリ・画素段階を合算したアトラスへのシェーダー命令の実行回数です。均一な 1 セルの 27 回は 3 領域 × 8 texel のチェックと 3 回の照明取得です。影のテクスチャ、他のデータ、GPU のキャッシュや実際のメモリ転送量は含みません。照明の差を検出したときは確認に使った回数が上乗せされます。読み取り削減率から FPS は予測できません。

均一性の検査はアトラスの各領域で最大 3 × 3 × 3 texel とし、点・スポット・面光源の登録 12 件、加算ボリューム登録 8 件・重なり 2 件を検査の上限にしました。これらを超えても光源を省略しません。共有を見送り画素ごとの計算を使います。画質優先でのジオメトリシェーダーは、6 三角形ずつに分けて 2 回起動し、各組から両眼に出力します。共有に必要な追加データを渡すため、形状だけを共有する設定より実行コストが大きくなる場合があります。

比較には L0 と L1 の片方だけを変えた場面、動く光源、EVSM の影、加算の重なり上限、範囲を外れた画素、片目だけに見える形状、滑らかな法線、回転、霧の有効なシェーダー、法線バイアスを含めました。明暗のある大きな面では Linear・単色で従来の頂点近似が 8,192 画素中 8,190 画素で基準と異なり、画質優先の差は 0 画素でした。

### 再現手順

ZIP の展開先で 0.6 と同じ依存関係を用意します。下の順で shared-lighting-result.json、shared-gamma-result.json、オフライン比較用 HTML、vrclv-compile.json を再現できます。HTML は 9 場面のフレームバッファを保存し、左右を切り替えられます。展開して DecompressionStream を使えるブラウザーで開いてください。

```bash
python Tests/shared_lighting.py /path/to/CGIncludes
python Tests/shared_lighting.py /path/to/CGIncludes --gamma
python Tests/compare_stereo.py /path/to/CGIncludes
python Tests/compile_vrclv.py /path/to/CGIncludes
```

0.7 のコンパイル検査は 218 ステージでエラー 0。公式ライブラリのループ最適化ヒントでは従来と同じ警告が出ます。Editor 用 C# は 0.6 と同じ参照 DLL でコンパイルしました。0.6 の Udon スクリプト、既存のアセット ID、VRCLV のライブラリは変更していません。

## 0.6 の両眼描画

GPU Expansion の実際の HLSL を glslang と SPIRV-Cross で変換し、Mesa llvmpipe の 2 層の描画先に出力しました。各眼の解像度は 192 × 192 です。13 場面と 16 構成で 208 回描画し、参照専用の 26 回を除く 182 回で、左右合計 13,418,496 画素の RGBA8 が参照画像と一致しました。背景も母数に含みます。空の画像で誤って合格しないよう、表示対象がある場合の描画と、各眼の出力頂点数も検査します。

| 照明なしの 52 場面ずつでの合計 | 左右別 | 形状を共有 |
|---|---:|---:|
| 頂点シェーダーの呼び出し | 216 | 216 |
| ジオメトリシェーダーの呼び出し | 216 | 216 |
| うち形状を実際に読み出した回数 | 144 | 88 |
| 行列・色テーブルの読み取り | 360 | 184 |
| 三角形データの読み取り | 4,620 | 2,674 |
| Hi-Z の読み取り | 48 | 32 |
| 左眼に出力した頂点 | 1,836 | 1,836 |
| 右眼に出力した頂点 | 2,124 | 2,124 |
| 出力した三角形 | 1,320 | 1,320 |

計数には変換後のシェーダーに挿入したカウンターを使いました。テクスチャの読み取りはコード上の実行回数です。キャッシュ、実際のメモリ転送量、消費電力、処理時間は計測していません。共有時は片側の入力ですぐ終了し、もう片側から両眼分を出力します。最大出力が増えるため、実機で速くなるかは要確認です。

- 共有テーブルと個別追従、単色とテクスチャ、片目のみ、壁際、Hi-Z の範囲端、鏡モード、近距離、背面、端数の三角形、複数物体の混在を検査しました。鏡モードはフラグ入力の模擬です。
- 照明なし、および一定の環境光と霧を与えた VRCLV の画素拡散光・頂点拡散光は、左右別の直接描画を参照にしました。一定の環境光での一致は、空間変化が大きい場面で頂点拡散光が画素拡散光と同じになることを保証しません。
- 鏡面反射のテストでは方向成分のある環境光を使い、左右別版の各眼の結果と比較しました。描画範囲は別に直接描画とも比較しました。実際の VRCLV Manager を使ったベイク結果は未検証です。
- 共有の有無、霧、遮蔽、照明、ガンマなどの組み合わせで全 158 ステージをコンパイルしました。内訳は vrclv-compile.json にあります。glslang では一部のループ最適化ヒントに警告が出ます。DX11 の実機コンパイラは未検証です。
- Editor 用の C# は UnityEngine 6000.0.67 と UnityEditor 2020.2.2.1 の参照 DLL を使って検査しました。Unity 6 の Editor 本体でのシーン複製、キーワードのビルド時除外、VRChat 内の SPI 出力は検査対象外です。0.5 の Udon テンプレートは変更していません。

### 0.6 の再現

ZIP 直下から EGL と OpenGL 4.3 に対応した環境で実行します。Python の numpy、moderngl と、PATH 上の glslangValidator、spirv-cross が必要です。描画試験の前提は同梱の Tests/hiz.atlas です。比較用の出力は pair-result.json と vrclv-compile.json に収録しています。

```bash
python Tests/render_pair.py /path/to/CGIncludes
python Tests/compile_vrclv.py /path/to/CGIncludes
```

## 0.5 の追加検証

| 対象 | 入力と判定 | 結果 |
|---|---|---|
| VRCLV の照明 | RED_SIM 公式 v.3.0.1 の受光用ファイルと SDLight.cginc を使い、合成アトラスと光源を数式と比較 | 124 件合格。RGB 各成分の最大絶対誤差 2.67 × 10⁻⁷ |
| 実シェーダーの座標と照明 | Resident、Moving、Expansion の共有・個別の 4 系統に拡散と鏡面の計 8 構成。位置、法線、UV、RGB を検査 | 104 回の描画、内部 70,832 画素。RGB 最大絶対誤差 1.91 × 10⁻⁶ 以下、法線 4.1 × 10⁻⁷ 以下 |
| バリアントのコンパイル | 上のシェーダーと Native Indirect Lab、比較用シェーダーで、霧・両眼・インスタンシング・遮蔽・機能除外などを組み合わせる | 104 ステージでエラー 0。glslang は公式ライブラリの一部のループ最適化ヒントを無視 |
| Screen Skip | 同梱のテンプレートを .NET 8 の模擬環境で検査。待機中、カメラ消失、両眼の移動、無効化、失敗時の復元など | 55 シナリオ、124 項目合格。SDK 参照 C# コンパイルも成功 |
| 0.4 と 0.5 の比較 | 90 Hz、900 フレーム、Live Depth 有効、VR で 1 区画が隠れ続ける固定視点 | 読み戻し 113 → 1、Blit 565 → 5、マスク書き込み 225 → 1。VR の左右眼確認は毎フレーム維持 |

照明試験では通常・加算・回転・プローブ混合・動的光源の入力・点・スポット・面光源・キューブ Cookie・LUT・EVSM の影・クラスタマスク・鏡面・ガンマ・無効時の元色を含みます。Unity の出力を直接測った値ではありません。Mesa llvmpipe 上で変換した HLSL にテスト値を与え、数式を独立に評価して比較しました。座標検査では診断用の追加出力を使用しました。Packed の CPU 結合、公式 Manager の起動や VRCLV の実ベイク、シェーダーのビルド時除外、Unity のインポート、Udon VM 用の変換、クライアント内での挙動は未検証です。

Screen Skip の測定は 0.4 の配布スクリプトと 0.5 の同梱スクリプトを同じ模擬 API で実行した呼び出し回数です。動きが大きい場合は再判定が増えます。GPU 時間や FPS の改善率を示すものではありません。VRCLV 本体の Udon とワールドの他のギミックは計測に含みません。

### 0.5 の再現

下の 0.4 の再現環境に加え、次のスクリプトを ZIP 展開先の直下で実行します。比較対象は vrclv-compile.json、vrclv-result.json、lv-geometry-result.json です。

```sh
python Tests/compile_vrclv.py "$CGIncludes"
python Tests/render_vrclv.py "$CGIncludes"
python Tests/render_lv_geometry.py "$CGIncludes"
```

Udon の計測条件とコマンドは readback-cost.txt、集計は readback-call-counts.csv にあります。Unity 内では Tools > Teleology > Run Light Volumes Test を実行できます。元のワールドでの実測には Frame Sample と SDK の Build & Test を使用してください。

## 0.4 の追加検証

同梱の Expansion.shader、Cull.compute、Draw.shader を glslangValidator、SPIRV-Cross 経由で Mesa llvmpipe に渡して実行しました。Direct3D 11/12 や VRChat クライアントでの実行結果は含みません。Unity の CGIncludes は 6000.0.67f1、Editor 用 C# の参照環境は後述のとおりです。

| 対象 | 実行内容 | 結果 |
|---|---|---|
| SDK の公開経路 | 3.11.0-beta.3 の Udon Graph とラッパーの DLL 3 本に含まれる UTF-16 文字列を照合 | VRCGraphics の Graph と実行ラッパーでそれぞれ DrawMeshInstanced 9 種類、Blit 7 種類。調査した間接描画の識別子は 0 件 |
| VRChat 向け GPU Expansion | 25 組のキーワードで頂点・ジオメトリ・フラグメントの計 75 ステージをコンパイル。46 条件でプリミティブ出力数と画像を照合 | 1,769,472 画素の不一致 0。物体 256 個すべてが壁に隠れたケースでは 256 点から三角形出力 0 |
| 両眼の模擬描画 | 2 個体を左右眼で描画。配列テクスチャの 2 層を検査。上の画素数に含む | 両眼に表示する条件で 4 三角形、右眼にだけ表示する条件で 2 三角形。後者の左 0 画素、右 1,167 画素 |
| Native Indirect Lab | 配布する Compute の深度縮小と可視判定、描画シェーダーを変換して実行。合成深度で 10 回のインデックス付き間接描画 | 描画前の読戻し 0 回。深度 90 段と可視 ID が一致。画像を照合した 9 条件の 2,359,296 画素で不一致 0 |
| 独立した間接描画テスト | OpenGL で別実装の GPU 判定と描画引数生成を実行し 8 条件で CPU の基準と照合 | 131,072 画素で不一致 0。全表示 4,096、全遮蔽 0、疎な配置 15、視点変更 649 → 616 → 649 個 |

- Expansion ではテクスチャと単色、共有行列と個別行列、移動、視錐台、鏡のフラグ、固定壁、ベイク済み深度、端数の 13 / 65 / 3,073 三角形などを検査しました。比較画像の基準は期待される対象だけを通常の三角形で直接描画したものです。シェーダー間の uniform バインドと整数属性の補間指定を GLSL 用に揃えています。Unity のシーン変換、インポート、実機の VR モードの確認は含みません。
- Native Indirect Lab の合成深度テストで、4,096 候補が完全に隠れた場合の描画数は 0、深度に 1 画素だけ穴がある場合は 1 でした。描画引数へのカウンタ転送は OpenGL の GPU バッファコピーで代替しました。Depth.shader と Difference.shader はコンパイル検査のみです。Unity の RenderMeshIndirect 呼び出しとプレビュー UI は未実行です。
- SDK の調査は確認した版とシンボルに限られます。公開ドキュメントと同梱 SDK 内のシグネチャを照合するための参考情報です。UnityEditor や VRChat の DLL は同梱しません。

### 0.4 の追加試験を再現するには

ZIP 展開先の直下で、Python 3、NumPy、ModernGL、glcontext、Mesa EGL、GL 4.3、glslangValidator、spirv-cross を用意します。CGIncludes を該当する Unity のヘッダーのディレクトリ、WORLDS を展開した SDK の com.vrchat.worlds ディレクトリに設定します。

```sh
python Tests/sdk_drawing.py "$WORLDS"
python Tests/render_expansion.py "$CGIncludes"
python Tests/native_kernel.py "$CGIncludes"
python Tests/indirect_gpu.py
```

出力例は順に sdk-drawing.json、expansion-result.json、native-kernel.json、indirect-gpu.json です。数値は機能テストの条件であり、実機での処理時間を示すものではありません。

## 0.3 の追加検証

| 対象 | 測定内容 | 結果 |
|---|---|---|
| 6 面の深度ベイク | C# 実装を .NET 8 で実行し、占有セル 50,098 個を検査 | 500,980 本の検査と 4 件の穴のテストに合格 |
| Hi-Z Probe | Moving と Resident のシェーダーで 20 段階をコンパイルし、単色の実描画を比較 | 遮蔽時 0 画素。視点が領域外、壊れたテクスチャ、穴などでは表示 |
| 区画別の遮蔽 | 4,500 件中の除外対象 621 件を、壁の座標に沿う観測者の箱 8 頂点と対象の箱 8 頂点で検査 | 39,744 本で誤除外 0 件 |
| 実行時の階層深度 | 64 → 32 → 16 → 8 と区画マスクを実行。2 枚の壁、隙間、厚み、読戻しの古さ、途中の失敗を確認 | 57,792 本のサンプルで誤った深度証明 0 件。単独で隠せない対象を 2 枚の壁で除外 |
| UdonSharp 制御 | 配布テンプレートを .NET 8 で模擬カメラ・模擬 GPU と実行 | 36 ケース、71 項目合格。左右眼、ビット復旧、時間切れ、コールバック遅延、4 段の順序など |

シェーダー試験は実ファイルを glslangValidator から SPIR-V、SPIRV-Cross 経由で GLSL に変換し、Mesa llvmpipe で実施しました。数値はサンプル上の結果です。誤除外が発生しない保証、クライアント内の描画命令の削減数、速度を表す値ではありません。

UdonSharp テンプレートは公式 VPM の com.vrchat.worlds と com.vrchat.base 3.11.0-beta.3 を使い、実際の SDK DLL、UdonSharpBehaviour.cs と属性のソースを参照して C# コンパイルしました。依存するシリアライズ、UdonBehaviour の格納型と内部の型 ID 補助には検査用スタブを使用しています。SDK 側の非公開フィールドの未割当警告 1 件があり、配布コードの C# エラーはありません。Udon VM 用のコンパイルとプレイテストは未実施です。検査用 SDK や Unity 本体は同梱していません。

### 再現手順

- HiZTests.cs と Assets/Teleology/Editor/HiZMath.cs だけを .NET 8 Console プロジェクトで実行します。最初の引数に生成先のパスを渡すと Tests/hiz.atlas と同じテスト入力を生成します。
- ReadbackTests.cs と Assets/Teleology/Extras/TeleologyVisibility.cs.txt のコピー（拡張子を .cs に変更）のみで別の .NET 8 Console プロジェクトを実行します。模擬 API は Unity プロジェクトに入れないでください。
- 下記の EGL 環境にて ZIP ルートから Tests/render_hiz.py、Tests/render_layers.py、Tests/render_live.py を python で起動します。それぞれ最初の引数は Unity 6.0.67f1 の CGIncludes フォルダーです。結果は hiz-result.json、layer-result.json、live-result.json に収録しています。
- Unity 内では Tools > Teleology > Run GPU Test を実行します。続いて同じ視点・解像度でベイクと Screen Skip を切り替えます。まず新しい区画レイヤーを割り当てた状態で enableExperimental を無効にし、その後に有効化して、レイヤー移動自体の影響を分離してください。主カメラ、ミラー、写真、VR 両眼、急旋回・テレポートで確認します。

## 0.2 の追従・遮蔽

- test_wall.py で回転、非一様な拡大、せん断、両側から見た場合を含む 102,400 ケースと 10 の境界条件を検査。独立した倍精度の 8 頂点と壁の交差検査で 18,649 件が完全遮蔽。そのうち 12,594 件を除外し、見える対象の誤除外は 0 件。中心だけを使う比較実験では 4,985 件の誤除外が出ました。結果は wall-result.json。
- render_motion.py で実際の Moving と Resident のシェーダーを各 6 構成、頂点とフラグメント合わせて 24 段階コンパイル。SD_SOLID と SD_WALL を同時に有効にした各シェーダーを SPIRV-Cross 経由で EGL のソフトウェア描画にかけました。両方式で壁の後ろは 0 画素、手前 484、端 64、移動して出た後 64、拡大してはみ出した後 256。鏡・撮影・顔ミラー・正投影・近接・斜めのクリップ面を模したパラメーターは全て 64 画素で、除外を回避しました。結果は motion-result.json。Unity のカメラや実際の VR 機器での検証ではありません。
- 再現手順は下の Linux 環境で python Tests/test_wall.py と python Tests/render_motion.py /path/to/CGIncludes です。Unity 上の確認には Tools > Teleology > Run Motion Test を使用します。

## 実行済み

- Editor 用 C# を Roslyn 4.3.1、.NET Standard 2.1、UnityEngine.Modules 6000.0.67、UnityEditor 2020.2.2.1 の参照 DLL でコンパイル。エラー・警告なし。UnityEditor 側は旧版の参照を代用した API 検査です。Unity 6 Editor コンパイルの保証ではありません。
- 実装と同じ Spatial.cs を .NET 8 で実行。固定シード 446 の 250 ケースで分割後の点の重複・欠落、入力順を反転したときの所属、幅・個数・頂点・インデックス上限を検査しました。空配列、離れた 2 部屋、インデックス上限、容量比較も合格。単独で既に上限を超える物は実用時の最小個数制限で除外します。
- verify_gpu.py で Mesa llvmpipe 上の GLSL 等価式を実行。4,096 配置、65,536 頂点。ワールド座標の最大絶対誤差は 0.000489 Unity 単位未満。行入れ替え 47 件と配置ずれ 46 件を全て検出。詳細は gpu-result.json。
- render_shader.py は配布 ShaderLab から CGPROGRAM を読み、Unity 6000.0.67f1 の CGIncludes と glslangValidator で HLSL から SPIR-V を生成。単色・テクスチャ・霧付き両眼 2 種の各頂点とフラグメント、合計 8 段階がコンパイル成功。通常の単色・テクスチャを SPIRV-Cross で GLSL に変換してソフトウェア描画し、各 128 × 128 ピクセルを独立に算出した参照配列と比較しました。2 枚とも最大チャンネル差 0。詳細は render-result.json。両眼の画像、Unity によるバリアント保持、実機の Direct3D は未検証です。

## 空間分割の計算例

64 × 64 個の立方体を 1 m 間隔に配置。最大幅 16 m、16 × 16 m の軸平行な視野を格子上の 2,401 か所にずらし、交差したグループ内の全物体を数えました。厳密に個別判定した場合は毎回 256 個です。透視投影、遮蔽、実カメラの描画、GPU 性能の測定は含みません。

| 上限 | 全グループ | 視野に触れる平均グループ | 処理対象の平均個数 |
|---:|---:|---:|---:|
| 16 | 256 | 22.42 | 358.68 |
| 32 | 128 | 13.53 | 432.89 |
| 64 | 64 | 8.16 | 522.45 |
| 128 | 32 | 5.48 | 701.57 |
| 256 | 16 | 3.68 | 942.11 |

上限 64 の場合、24 頂点・36 インデックスのテンプレートと表は 303,616 バイト、全頂点を複製して結合する場合は 2,260,992 バイトです。これは 1 つのテンプレートを全グループで共有するケースの論理サイズです。材質などのコストを含まないため、メモリ全体の削減率には使えません。全数値は spatial-results.csv にあります。

## 再現

1. .NET 8 の空の Console プロジェクトに SpatialTests.cs と Assets/Teleology/Editor/Spatial.cs だけを入れて、dotnet run -c Release で実行します。
2. EGL 対応 Linux と Python 3、numpy、moderngl、glcontext を用意し、ZIP ルートから python Tests/verify_gpu.py を実行します。
3. glslangValidator と spirv-cross を PATH に追加し、python Tests/render_shader.py /path/to/CGIncludes を実行します。Unity 公式配布の 6000.0.67f1 の組み込みシェーダーに含まれる CGIncludes を使います。別バージョンでは定数バッファの配置が変わる可能性があります。
4. Unity 内での比較は Assets/Teleology/README_JA.txt の手順を使用してください。
