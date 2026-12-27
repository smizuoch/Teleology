# Teleology 0.13.0 の実装・検証記録

対象は VRChat Worlds の Unity 6 β 系、Windows x64、DX11、Built-in。追加 Udon は 0。今回の対象 24 項目は修正 3、改善 11、新規 10。条件付き機能は個別に有効化してください。既存の生成物は元シーンから再生成してください。

## ここまでに確認したこと

- Editor の C# 66 ファイルは、Unity 6000.0.67 系の Engine と代替の UnityEditor 2020.2.2 参照、Roslyn C# 9、.NET Standard 2.1 でコンパイルしました。Unity Editor 本体、SDK、UdonSharp、DX11、VRChat、HMD は実行していません。
- [21組の検査](Suite013.txt)と [Unity参照でのCPU画像検査](Runtime/Quality013.txt)に合格。時間の反例は [視点別結果](Runtime/Regressions013.txt) を参照。計測の例は合成値です。
- [旧版との比較](Runtime/Readbacks013.txt) では、直前の0.12.0 ZIPに対し12系統、2,849バッファ、84,742,258画素の生データが一致しました。SHA-256 は e5125492d2d5cf81ab0cf81b59f8e7d6d37b72cf49d4d5ecb064392b20b63016 です。別の追加試験とは入力が重なるため件数は合算していません。
- 変換描画には glslang、SPIRV-Cross と Mesa llvmpipe を使用。変換試験や模擬試験は実機承認に含めません。GPV公式版との差と、同じ機能の旧版からの差は別の比較です。
- [メッシュと方式選択](Geometry13.md)・[シェーダーと粒子](ShaderAudit13.md)・[可視性](Visibility13.md) に個別手順と制約を記載しています。0.12.0以前のログも比較資料として残しています。

## 24件の変更

|ID|優先|対象|区分|実装範囲と制限|主なコード|
|---|---|---|---|---|---|
|A01|P0|一部視点の大幅な悪化を検出|修正|同じ視点で変更後の両測定が変更前の遅い方を20％超かつ0.25 ms超上回れば時間判定で棄却。中央値だけなら通る1眼の反例で確認。|SDTrialPolicy|
|A02|P0|画質の読戻しと速度の採点を分ける|改善|ウォームアップ後、各眼でCamera.Renderを5回測定。中央値を用い、色と深度の読戻しを分離。最終の時間検査はABBA。実機GPU時間は別。|SDQuality・TimingWindow|
|A03|P0|Unlitの頂点数と共有率を正しく数える|修正|RendererとMeshFilterから有効な参照を1回ずつ集計。30＋42頂点は72・共有率0％、同じ30頂点2個は60・50％。|SDSceneAudit|
|A04|P0|圧縮後の頂点とバイト数で予算を判定|修正|圧縮後の頂点・属性・共有テーブルなどで見積もり、生成時にも照合。合成立方体4,096個が1 MiBの予算に収まる。|Planner・Builder・SDWorldLayout|
|A05|P0|実機の証拠を探索結果と結びつける|改善|生成ごとにManifest、Runtime、BenchmarksのTSVを保存。実機値を手動で結び、欠測・重複・条件違い・画質不合格を区別。|SDCandidateBook・SDRuntimeMetrics|
|A06|P0|既知名の改変版と未知シェーダーの検査をそろえる|改善|登録済みの外部シェーダーも構造・依存・キーワード・DX11パスを検査。不明時は元の描画を維持。|SDShaderAnalysis・WorldShaders|
|A07|P0|SDKビルド前後で必要なバリアントを照合|新規|Shader Variants の Start audit と End audit で要求とコンパイル前の通知を比較。通知のないケースは未判定。最終バンドルの内容は別途確認。|SDVariantAudit・SDVariantRules|
|A08|P0|統合時のLight Probe差を防ぐ|改善|Light Probeのモードと共通アンカーで分離。個別補間が必要ならRendererを維持し、CustomやLPPVは変換しない。|Planner・Builder|
|A09|P0|鏡と撮影カメラを独立した検査対象にする|改善|鏡の正面と斜めを反射投影し、裏を直接検査。撮影・ズーム・追加カメラも個別比較。最大2鏡、追加2台。HMD・VRCの代替試験は不可。|SDScenarioSuite|
|A10|P1|現状維持を含めて描画方式を競わせる|改善|適格な固定Unlitを元の描画とPacked・Native・Moving・Resident・Expansionで比較。画質維持の時間判定時に適用し、僅差なら配置を維持。|SDGeometryTrial|
|A11|P1|共有メッシュを一度だけ最適化して再共有|新規|変換の安全を確認できた共有メッシュを1回だけ最適化。利用先ごとの条件が一致しないグループや部分的な失敗時は元の参照を維持。|SDMeshOptimizer・SDAutoPlan|
|A12|P1|同時に見える物の情報を増やす|改善|任意の深度付きID描画から面積と同時可視を推定。最大8視点を配置計算に使用。検査画像に写らない物も残す。|SDCoverage・SDWorldLayout|
|A13|P1|壁を選ぶ基準に節約量を加える|改善|既に遮蔽される物を重複評価せず、追加の壁で隠れる頂点と面積から検査費用を引いて選定。固定の不透明壁に限定。|SDOcclusion・SDVisibilityCore|
|A14|P1|分岐で遅くなる場所に単純な判定も残す|新規|GPU Visibility VariantsでHi-Zの固定4点読込と早期終了を比較。固定は読込増があるため既定は早期終了。グループの親を選んで検査。|SDVisibilityVariants|
|A15|P1|複数マテリアルと検査視点の不足を扱う|改善|メッシュ・レイヤー・材質の順序を照合し、代表の各枠を隠して画面に出ることを確認。全枠が検証できない群は維持。|SDMaterialTrial|
|A16|P1|GPU Particle Volumesを自動比較に接続|新規|公式GPV 1.1.0のSimple系を任意で比較。依存とマスク変更、周波数を固定した画像、保存後の差を検査。Managerの実行は未確認。|SDParticleTrial|
|A17|P1|端末・場面に合わない探索履歴を分ける|改善|旧版と履歴を分け、シーンの依存、SDK、端末、描画・検査条件などで分離。別設定のキャッシュは参照しない。|SDLocalHistory・SDSceneAudit|
|A18|P1|動く仕掛けの状態と時間を固定して比較|新規|任意の対応AnimationClipの開始・中間・終端とAudioLink静止入力を別々に検査。任意のUdon・ネットワーク・時刻全体の再生は対象外。|SDScenarioSuite|
|A19|P2|GPU Expansionの12三角形単位の境界|新規|任意の12面ごとの保守的な境界判定を全体境界と比較。面順を維持。追加32バイト／組と行末余白、2テクセル読込を伴う。|SDVisibilityVariants・Expansion|
|A20|P2|複数地点のベイク済みHi-Z|新規|最大4地点のベイク。各眼が有効範囲内の地点を選び、圏外では遮蔽しない。複数地点の深度容量は約4倍。既定は単点。|HiZProbe・HiZ|
|A21|P2|UIの再構築と入力処理を診断|新規|Canvas単位で文字、アニメ階層、Raycast Targetと入力先の候補をPlan.txtへ。実再構築の頻度は未測定。入力・階層は変更しない。|SDSceneAudit|
|A22|P2|追加カメラとRenderTextureの負荷見積もり|改善|追加カメラの有効状態、RTの重複、MSAA、想定更新頻度、対象レイヤーから負荷を見積もる。未確定の動的RTは別記。|SDSceneAudit|
|A23|P2|複数の性能条件で候補を残す|新規|時間・最悪視点・配置容量・場面別比率を比較し、希望時に別案を最大4件保存。実機の端末と条件別に固定案を推奨。実行中の切替は行わない。|SDCandidateBook・SDRuntimeMetrics|
|A24|P2|描画順の変化に耐える粒子ID|新規|並べ替え対策の明示IDを任意で追加。模擬した並べ替えで差のある条件は136／192から0／192へ。1粒子4バイト増。既定オフ。|ParticleMesh・Particle.cginc|

## 30件の検証台帳

最終合格は 0/30。25 件に関連する一部検査を実施し、5 件の指定試験は未実施です。「参照」は参照アセンブリでのコンパイル、「模擬」は一部ロジック・合成入力、「変換描画」は変換後のシェーダーまたは参照実装を使った試験です。すべて実環境での確認が残っています。

|ID|優先|対象|範囲|今回の証拠と不足|実機の確認条件|資料|
|---|---|---|---|---|---|---|
|V01|P0|指定版のUnity Editorで取り込む|参照|C# 9でEditor全66ファイルをUnity 6000.0.67系Engineと代替Editor参照でコンパイル。パッケージのGUID・参照を検査。|Unity 6000.0.67f1と対象SDKで新規導入・上書き導入。コンソールエラー、Missing、参照切れ、Unexpected keywordがない。|[Release013.md](Release013.md)|
|V02|P0|標準サンプルと自動最適化を通す|模擬|21組のロジック試験と画像・方式選択用の試験を実行。メニュー操作は未実行。|Run Image Test、Run Auto Test、Run Evolution TestとGPU・照明テストを対応環境で実行。出力と元シーンへの復帰を確認。|[Suite013.txt](Suite013.txt)|
|V03|P0|保存・再読込・リロード・失敗復帰|模擬|方式選択時の例外・中断・後片付けと履歴の破損時復旧を確認。Unityのシーン再読込は未確認。|保存後のUnity再起動、Prefab、取り消し、中断、書込失敗で元ファイルと参照が不変。生成物の単独再読込が通る。|[Runtime/Geometry13-result.txt](Runtime/Geometry13-result.txt)|
|V04|P0|SDKでWorldをビルドする|未実施|SDKを実行できる環境なし。監査機能を用意し、パッケージ内の既存Udon用ファイルの不変を検査。|元と生成後をそれぞれBuild & Test。非VRで起動し、対象アセットと依存が揃い、Editor専用コード・追加Udonが混入しない。公開操作は不要。|[ShaderAudit13.md](ShaderAudit13.md)|
|V05|P0|DX11用の実コンパイルとビルド後の表示|変換描画|VRCLV関連306ステージと可視性152ステージを変換。一部ループ属性の警告あり。DX11コンパイラとSDK最終結果は未確認。|D3D11で実際に必要な色空間、霧、SPI、影、ライトマップを実行。欠けたパス、誤フォールバック、描画消失を0件にする。|[vrclv-compile.json](vrclv-compile.json)|
|V06|P0|HMDでSPI・左右の描画先を確認|変換描画|左右用の変換コード、眼ごとの境界と視点別地点選択を比較。HMD実投影は未確認。|両眼の配置、眼の入れ替わり、片眼の重複、視界端と近距離を確認。HMDの非対称投影や利用可能な別描画経路も記録。|[Visibility13-result.json](Visibility13-result.json)|
|V07|P0|鏡と顔用ミラーの実表示|変換描画|鏡・顔鏡のフラグを含む可視性比較。Editorの斜め反射投影と実ミラーは未実行。|反射レイヤー、鏡の遮蔽ON/OFF、解像度、MSAA、斜め視点、複数鏡で両眼を比較。映り込みやちらつきに差がない。|[Visibility13.md](Visibility13.md)|
|V08|P0|撮影・配信カメラとズーム|変換描画|撮影フラグ、斜交と正投影の合成入力を確認。撮影マスク・ズームの実機試験は未実施。|縦横比、画角、ズーム、撮影マスク、鏡越しの撮影を比較。画面外にある被写体の消失や露出差がない。|[Visibility13.md](Visibility13.md)|
|V09|P0|HDR、深度、MSAA、ポスト処理の同時使用|模擬|片眼のHDR・色・深度の異常を注入して棄却を確認。透明とCutoutは別に128比較。MSAAやポスト処理の同時実行は未実施。|対応する画質設定で本番の色・深度、細線、Cutout、Bloom、透明重なりを確認。厳密な画質保証に必要な検査が欠けた案は未承認。|[SDScenario-result.txt](SDScenario-result.txt)|
|V10|P0|実機VRChatのフレーム時間|模擬|実機表の合成値と視点別の遅延反例で判定を検査。実測FPS・フレーム時間はなし。|同一条件で元・0.12・候補を反復。CPUとGPUの取れる指標、P50/P95/P99、目標フレーム時間を超える割合を記録。不明値は欠測。|[SDRuntimeMetrics-result.txt](SDRuntimeMetrics-result.txt)|
|V11|P0|実際のFrameTimingManagerと計測負荷|模擬|Frame Sampleの開始・停止・欠測、P95とP99、90Hz超過率を含む33件。測定自体の負荷は未確認。|Main、Render、GPU、Present待ち、タイムスタンプ遅延、欠測、重複、VSyncを確認。計測を切った比較も行う。|[SDTimingWindow-result.txt](SDTimingWindow-result.txt)|
|V12|P0|公式VRCLV Managerと実ベイク|変換描画|VRCLVの合成入力と変換後シェーダーの描画を比較。公式Managerのベイク・動作は未実施。|3.0.1で実ベイクし、通常、加算、回転、境界、Probe混合、Manager無効、実行中の切替を確認。既存Unlitに受光を勝手に追加しない。|[Runtime/Readbacks013.txt](Runtime/Readbacks013.txt)|
|V13|P0|代理Rendererの受光差を調べる|模擬|アンカーや受光条件の異なる32ケースで方針を確認。実ベイクでの補間結果は未測定。|色の異なる2つのProbe付近に物体を置き、グループ化前後を比較。VRCLVの内外を移動。差があれば分けて元の受光を保つ。|[Runtime/Geometry13-result.txt](Runtime/Geometry13-result.txt)|
|V14|P0|誤遮蔽を実際のカメラで検出|変換描画|追加の可視性344描画・25,362,432画素で差0。別の壁試験では102,400サンプルの誤棄却0。実カメラは未実施。|壁際、窓、細い穴、階段、片目、急旋回、テレポート、Probe圏外で確認。従来見える物の欠落を0件にする。|[Visibility13-result.json](Visibility13-result.json)|
|V15|P0|UnityのBake Occlusionと併用|未実施|Unityのオクルージョンデータ生成・併用は未実施。独自Hi-Zとは別の試験。|元・生成後でベイクをやり直し、壁の背後、開口部、動的Occludee、鏡を検査。カメラ別に描画漏れとCPU費用を記録。|[Visibility13.md](Visibility13.md)|
|V16|P0|固定・親追従・個別追従とギミック|変換描画|旧版と追従の24バッファを比較。親や個別のTransformを操作する実ギミックは未実施。|親の回転、非均一拡縮、移動、表示切替、材質交換、Animator、PropertyBlock、Udon参照を検査。対応外は変更せず、負の行列式は除外を確認。|[Runtime/Readbacks013.txt](Runtime/Readbacks013.txt)|
|V17|P0|主要カスタム材質の実画像|未実施|分類と保護条件は検査。主要製品を実際のワールドに組み込む画像比較は未実施。|無料で参照できる版を固定し、標準・発光・輪郭・影・Cutout・ロックを実シーンで比較。元描画維持と高速化を別に報告。|[ShaderAudit13.md](ShaderAudit13.md)|
|V18|P0|未知シェーダーの反例と版更新|模擬|同名改変、依存の欠落、不可視な枠、キーワード不足を検査。実プロジェクトでの更新は未確認。|同名の改変、include差替え、SV_VertexID、SV_InstanceID、ForwardAdd、ShadowCaster、GrabPass、Geometryを試す。危険例を自動変換しない。|[ShaderAudit13.md](ShaderAudit13.md)|
|V19|P1|クラスタ・影と動的光源の複合負荷|変換描画|合成照明と関連する変換後シェーダーの旧版比較。動的光源や影を複合した速度は未測定。|クラスタ有無、影、面、スポット、Cookie・LUT、移動光、鏡面を実Managerで切替。描画差とGPU時間を別に測る。|[Runtime/Readbacks013.txt](Runtime/Readbacks013.txt)|
|V20|P1|拡散光共有が通常計算に戻る境界|変換描画|通常計算への復帰を含む拡散光の合成試験とガンマ空間の出力比較。実HMDは未確認。|12/13灯、8/9ボリューム、重なり2/3、鏡面ON/OFFで結果を比較。片目の値を他方の視線依存成分に流用しない。|[shared-gamma-result.json](shared-gamma-result.json)|
|V21|P1|GPV Managerの更新とマスク|変換描画|公式1.1.0の点データと材質で試験。マスク検査コードを実装。Managerによる実行時更新は未確認。|包含・除外、マスク0・128、移動、境界、左右で異なるタイル、照明有無を比較。改変版を誤認しないことも確認。|[particle-prefabs-result.json](particle-prefabs-result.json)|
|V22|P1|粒子IDと本家との差|変換描画|公式対照192条件で被覆差0、RGBA8の差は9画素、最大1階調。ID試験は並べ替えを模擬。実ビルドの順序は未確認。|実ビルドで粒子の順序、ID 0、サイズ、回転、時間変化を追跡し、差が消えるか再現するかを記録。|[particle-result.json](particle-result.json)|
|V23|P1|標準22種と標準Mesh粒子|模擬|標準22種を含む142名称を分類。透明・Unlitなどで変換後の描画を別途比較。全22種の実ワールド表示は未実施。|Standard両種、Unlit、Particles、Skybox、UI、Sprite、TMP、VRC/Mobileの対象22種を1枚の検査シーンに配置。元描画を保つ種類も含める。|[TeleologyChecks.txt](TeleologyChecks.txt)|
|V24|P1|動画・AudioLink・ステージ照明|未実施|クリップとAudioLink静止入力の検査を実装。実動画・音源・照明機材による動作は未実施。|動画の開始・停止、無音と発音、VRSLの切替、カメラ・鏡・粒子を確認。周囲の統合による影響も見る。|[Release013.md](Release013.md)|
|V25|P1|同期・後入り・複数ユーザー|未実施|VRChatログイン・複数クライアント・通信を伴う検査は未実施。|Build & Testで複数クライアントを起動。オーナー交代、遅れて入室、同期表示、オブジェクトの再有効化を比較。|[Release013.md](Release013.md)|
|V26|P1|Screen Skipの変換と復元|模擬|既存の任意コードで66シナリオ・152確認。UdonSharp変換とVM動作は未確認。|利用する構成だけUdonSharp変換、非同期読出し失敗、停止、距離変更、他のマスク制御と競合する場合を確認。排他的な制御ができなければ使わない。|[TeleologyChecks.txt](TeleologyChecks.txt)|
|V27|P1|異なるGPUと場面別の悪化|模擬|比較表で端末・条件の混在と一部の悪化を検査。物理的に別のGPUでは未測定。|可能なら異なるGPU系列で密集・分散、屋内外、鏡、粒子、遮蔽なしを比較。実機の根拠が1台のみなら適用範囲を明記。|[SDRuntimeMetrics-result.txt](SDRuntimeMetrics-result.txt)|
|V28|P1|VRAM・容量・初回のカクつき|模擬|圧縮前後の配置上限と生成バイト数を検査。VRAM、AssetBundle、初回描画の停止時間は未測定。|元メッシュ残存、代理、行列、Hi-Z、RT、バリアント、初回入室・鏡の初回起動・再訪を独立測定。|[Geometry13.md](Geometry13.md)|
|V29|P1|履歴あり・なしで未知のワールドを比較|模擬|シーン別の読込・削除・破損・環境違いを確認。未知の実ワールドに対する改善率は未測定。|学習に含めないワールドと視点で固定案、履歴なし、履歴ありを比較。試行数、計測時間、品質棄却率も記録。|[SDIntegration-result.txt](SDIntegration-result.txt)|
|V30|P2|Native Indirect LabのUnity DX11実行|変換描画|既存のOpenGL参照実験で8回の間接描画を再実行。Unity DX11とVRChat内の描画は未実施。|UnityでIndirect命令、カウンター、深度、リソース解放、直接描画との差を確認。実ワールドの性能集計には含めない。|[indirect-gpu.json](indirect-gpu.json)|

## 比較用の成果物

元を保存し、Tools → Teleology → Auto Optimize から詳細設定を開きます。画質「維持」が既定です。「時間短縮を採用条件にする」を有効にすると組合せ比較と最終再測定の両方に明確な時間改善を要求します。無効時は小差の変換が採用される場合があります。描画方式を競う段階は独立して改善を要求します。どの設定でも Editor の提出時間は実機速度の代用に限界があります。

- Plan.txt は検査前の対象と診断、Build.txt は作業経過、Evolution.tsv は自己進化の全試行、Benchmarks.tsv は共通検査を通過した候補の記録です。layout_B は配置バッファだけを指し、VRAM 全量は含みません。profiles の欠落は未測定や不安定を表します。
- Manifest.tsv はシーン GUID と依存ハッシュ、設定、出力の対応表です。selected が World.unity、experiment が実機比較用の保存案です。保存案は最終の ABBA と予備視点検査を通していません。元と同じ Blueprint ID に注意してください。エディタ内の診断や比較案を外部に送信する機能はありません。
- Runtime.tsv は手入力用です。最初の3列を維持して行をコピーします。client、device、settings はバージョン、GPU・CPU・ドライバー、解像度・AA・Hz・SPI などが識別できる値にします。condition は同じ経路や場面、pair は1からの対応番号。フレーム数は300以上。目視と機能に問題がなければ visual は PASS、問題があれば FAIL。P50、P95、P99 と超過率は必須、CPU、GPU、VRAM は任意。ms、%、MiB を数字だけで記入し、欠測は空欄とします。測定は同じ経路と時間で A→B、B→A の順を交互にして繰り返してください。
- 台帳と測定表を同じフォルダーに置き、Tools → Teleology → Import Runtime TSV で測定表を選びます。各環境で全場面に3対以上の測定と全件の画質合格が必要です。P50・P95・P99 が 5% 超かつ 0.25 ms 超、または超過率が1ポイント超悪化した場合、中央値での悪化または2回以上の悪化で保留します。残った案から場面別の P95 比の平均が0.97未満で最小のものを推奨します。CPU・GPU・VRAM は併記のみです。これは候補を絞る運用上の基準で統計的保証はありません。
- 入力した計測値と端末名の出所は自己申告です。識別子は出力の取り違えを検出するためのものです。実機のビルドや計測ツールから自動的に署名を得る機能はありません。実機結果を取り込んでもシーンと探索履歴は自動で変更しません。

## 再実行

.NET 8、Python 3、描画試験は同梱の RESULTS.md 記載の依存を用意し、ZIP のルートから実行します。CG は Unity 6 の CGIncludes、GPV は展開済みの公式 1.1.0、OLD は比較対象 ZIP のパスです。

```sh
python Tests/RunChecks013.py
python Tests/RunRuntimeChecks.py "$OLD"
python Tests/CompareRuntime.py "$OLD" "$CG" --gpv "$GPV"
python Tests/Visibility13.py "$CG"
python Tests/ParticleIDs13.py "$CG"
python Tests/transparent_render.py "$CG"
```

## 対象外の6件

- GRD・BRGの直接移植。Built-inを維持。公式の対応条件が変わった場合のみ再評価する。
- WorldでのネイティブGPU間接描画。公開API、SDKでのコンパイル、クライアント動作を確認するまでEditor実験に限定。Expansionと区別する。
- 面の削除、強制LOD、微小物省略。画質維持の既定モードでは無効のまま。見え方の変更が許可された場合だけ別案とする。
- 片眼の最終色や鏡面反射を反対眼にコピー。両眼で等価と確認できる幾何・拡散光の中間結果だけ共有する。解像度・反射層を一律に減らさない。
- 追加Udonの常時監視と動く壁による遮蔽。既定の追加Udonは0を維持。動的な壁を静的な遮蔽物として扱わない。
- 別パイプライン・別プラットフォーム・有償限定連携。2022対応、Quest、URP/HDRP移行、STP・DLSS・VRS等の基盤置換、LTCGI・有料限定版の個別対応は分ける。外部AI APIも追加しない。
