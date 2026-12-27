# Teleology 0.13.0 のシェーダーと粒子の検証

## ビルド時に使う組み合わせの記録

1. Windows x64 のプロジェクトで、実際に提出する保存済みシーンを 1 つだけ開きます。自動処理を使った場合は採用した複製を開きます。
2. **Tools → Teleology → Shader Variants → Start audit** を選ぶと、シーンで使う材質から必要な組み合わせを抽出し、`Library/Teleology/Variants/expected.tsv` に保存します。
3. 他のビルドやシェーダー編集をせず、SDK の **Build & Test** を 1 回実行します。
4. **同じメニューの End audit** を選ぶと `Library/Teleology/Variants/comparison.tsv` を更新し、保存先を開きます。各回で同名ファイルを上書きします。スクリプトの再読み込みで記録は解除されます。その場合は最初からやり直してください。

| 記録 | 読み方 |
|---|---|
| OBSERVED | 記載した D3D の品質階層で、そのパスのステージが使うキーワードが一致 |
| NOT_OBSERVED | 対象パスの D3D データに、求めた組み合わせなし |
| NO_CALLBACK / NO_D3D_DATA | 通知なし、または D3D データなし。キャッシュやビルド経路も要確認 |
| UNKNOWN / CALLBACK_ERROR / SCENE_CHANGED | 判定保留。パス情報、記録中の例外、対象の変更を確認 |

Unity のコンパイル前通知を読み取るだけで、配列の変更や削除、ビルドの中断は行いません。判定は現在のサブシェーダー、パス番号、ステージ、シーンの材質・ライトマップ・霧などから求めた組み合わせに限ります。実行中だけ変わるキーワード、別パスへの切替、後段での削除、SDK の最終成果物までは確認できません。シーンを開き、左右の目、鏡、影、ライトとマスクの変化を実際に確認してください。

## 材質の保護

A06 では Unity 内蔵 Standard 系以外のメッシュ用 Instancing 候補を、登録名に関係なくソース・依存ハッシュ・キーワード・DX11 パスで検査します。SPI の出力や頂点行列を確認できない場合、頂点 ID 依存、ロック、特殊なパスでは元の描画を残します。以前の候補が対象外になる場合があります。

A15 では全枠が Instancing 候補で、メッシュ、レイヤー、材質の並びが同一の組を検査します。代表の Renderer で各枠だけを一時的に隠し、差が確認できる視点を探します。見えない枠や予算不足が残れば組全体を保持します。全オブジェクトを全方向から検証する方式ではありません。

## GPU Particle Volumes

A16 は **GPV 1.1.0 も比較** で有効にできます。公式 Simple / Simple Additive、公式の VRC Light Volumes 同梱ファイルと初期設定、使用中の Manager のソースを照合します。自動生成で設定が変わった場合は保留します。複製上で比較中のみ周波数を 0 に固定し、各 Renderer の元の状態、包含、除外、復元時の色・HDR・深度を左右 2 視点で照合します。画面が安定しない場合も保持します。通常の周波数でカメラ提出時間を各 2 回測り、無効値や明確な悪化では採用しません。提出時間は GPU の実行時間と異なります。

A24 の粒子 ID は既定で無効です。ビルド後の頂点並べ替えが確認された場合に限り有効化してください。COLOR32 に 4 バイト追加し、頂点とインデックスの合計は 16 bit 索引で 14 → 18 バイト、32 bit で 16 → 20 バイトです。半透明の描画順そのものが変わる場合、ID を保存しても重なり順は直りません。

## 再実行した検査

C# は .NET 8 で `UNITY_EDITOR` と `UNITY_6000_0_OR_NEWER` に加え、下表の記号を定義してテストごとにコンパイルします。実装ファイルの場所は `Assets/Teleology/Editor` です。

| テスト | 追加記号と実装ファイル | 結果 |
|---|---|---|
| SDShaderTests.cs | SD_SHADER_TEST、ShaderCatalog.cs、SDShaderAnalysis.cs、SDShaderRules.cs。SDShaderVariants.py の作業先を実行引数に指定 | 78 項目合格。既知名の改変、依存情報の欠落を含む |
| SDShaderTrialTests.cs | SD_TRIAL13_TEST、SDMaterialTrial.cs、SDVariantRules.cs | キーワード不足、余分な指定、枠の不可視、取消時の復元を含む 19 項目合格 |
| ParticleMeshTests.cs | PARTICLE_MESH_TEST、ParticleMesh.cs。公式 Dust_10000.asset を実行引数に指定 | 合成 8 件、異常入力 31 件、公式 10,000 点を確認 |
| ShaderCatalogTests.cs | ShaderCatalog.cs | 142 名称、303 項目合格 |

描画試験は `RESULTS.md` 記載の Python、glslang、SPIRV-Cross、EGL と llvmpipe を使います。以下の環境変数に Unity の CGIncludes ディレクトリと公式 GPV 1.1.0 のディレクトリをそれぞれ指定します。

```sh
python Tests/SDShaderVariants.py "$CG" "$WORK/variants"
python Tests/ParticleIDs13.py "$CG"
python Tests/particle_render.py "$CG" "$GPV"
```

- 元の点描画と、頂点配列だけを逆順にして索引を再対応した点描画の比較では、192 ケース中、SV_VertexID 利用時は 136 ケースで変化し、保存 ID では全ケース一致しました。
- 公式版と点描画は別の比較です。192 ケースで被覆差 0、RGBA8 の差は最大 1 段階でした。詳細は `particle-result.json` にあります。自動処理では検査画像の差を許容しません。
- C# の模擬 API と変換後のシェーダーを使用しました。Unity の実際のビルドが頂点を並べ替えるか、SDK ビルド通知の到達、Unity での保存・再読込、VRChat 実機の描画と速度は未検証です。
