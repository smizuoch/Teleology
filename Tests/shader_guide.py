"""Generate the offline Japanese shader routing reference from the release data.

Run python Tests/shader_guide.py from the extracted source archive.
Python 3.9+ and the standard library suffice. Does not query any remote source.
"""
from collections import Counter
from html import escape as esc
import json
from pathlib import Path
import re

ROOT = Path(__file__).resolve().parents[1]
TESTS = ROOT / 'Tests'
VERSION = '0.13.0'
CATALOG = (ROOT/'Assets/Teleology/Editor/ShaderCatalog.cs').read_text(encoding='utf-8-sig')
INVENTORY = json.loads((TESTS/'shader-inventory-result.json').read_text(encoding='utf-8-sig'))
STOCK = re.findall(r'"([^"]+)"',CATALOG.split('Stock=',1)[1].split('};',1)[0])
BASES = re.findall(r'case\s+"([^"]+)"\s*:', CATALOG.split('bool NativeBase(',1)[1].split('default:',1)[0])
CANDIDATES = [n for n in BASES if n not in STOCK]
TEST = json.loads((TESTS/'transparent-result.json').read_text(encoding='utf-8-sig'))
assert len(set(STOCK)) == len(STOCK) == INVENTORY['exact_unique_matches'] == 22
assert set(STOCK)==set(INVENTORY['shaders']) and not INVENTORY['errors']
assert len(BASES)==len(set(BASES))
proof=TESTS/'custom-sources-result.json'
SURVEY=json.loads(proof.read_text(encoding='utf-8-sig')) if proof.is_file() else {}
EVIDENCE=SURVEY.get('shaders',{})
CUSTOM=CANDIDATES+[n for n in EVIDENCE if n not in STOCK and n not in CANDIDATES]
assert not any(any(t in n.lower() for t in ('ltcgi','poiyomi pro','poiyomipro','patreon')) for n in CUSTOM)

ROUTES = {
    'native': ('一括描画の候補', 'World Shaders', 'シェーダーを維持して GPU インスタンシングを有効にします。'),
    'alpha': ('透明用に変換', 'World Shaders', '透明変換を有効にすると、条件に合う材質だけを変換します。'),
    'mesh': ('メッシュ粒子', 'World Shaders', '対応する Particle System の描画設定だけを調整します。'),
    'optimizer': ('Optimizer', 'Optimizer', '別のツールで固定物や動くオブジェクトを最適化できます。'),
    'keep': ('変更なし', 'World Shaders', '元のシェーダーを使い続けます。解析結果で使用箇所を確認できます。'),
}
SOURCE = {'vrc':'VRChat SDK','builtin':'Unity','tmp':'TextMeshPro'}
DECLARATION = {
    'UsePass provider':'UsePass の参照先に宣言あり','generator template':'生成用テンプレートに宣言あり',
    'none observed':'参照ソース内で未確認','explicit':'明示あり', 'procedural':'パーティクル用の宣言あり',
    'surface-generated candidate':'Surface Shader から生成される場合あり', 'none declared':'明示なし',
}
DESCRIPTIONS = {
    'Standard':'Metallic の設定、テクスチャ、ライティングを元の材質から引き継ぎます。',
    'Standard (Specular setup)':'反射色や光沢の指定を保ち、Specular のまま描画します。',
    'VRChat/Mobile/Standard Lite':'Surface Shader から生成されたコードを含め、Unity がインスタンシング対応を確認できる場合が対象です。',
    'VRChat/Mobile/MatCap Lit':'視点に応じた MatCap の反射を元のシェーダーで描画します。ベイク済み Light Probe があるシーンや独自のプローブ設定では、遮蔽が変わるのを防ぐため元のままにします。',
    'VRChat/Mobile/Toon Lit':'確認した SDK 版の通常描画パスには、メッシュの GPU インスタンシング宣言がありません。両眼描画への対応は別の機能です。',
    'VRChat/Mobile/Particles/Additive':'加算合成を保ちます。標準メッシュ粒子用の頂点ストリームには変更しません。',
    'VRChat/Mobile/Particles/Multiply':'背景との乗算合成を保ちます。標準メッシュ粒子用の頂点ストリームには変更しません。',
    'VRChat/Mobile/Particles/Alpha Blended':'アルファ合成と粒子の描画順を維持します。標準メッシュ粒子用の頂点ストリームには変更しません。',
    'Unlit/Color':'単色で描くメッシュ向けです。色や配置を確認して、Optimizer で対象の親を指定します。',
    'Unlit/Texture':'テクスチャで描くメッシュ向けです。UV や材質の違いは Optimizer で解析します。',
    'Unlit/Transparent':'元のアルファ値で合成し、深度を書き込みません。個別の Renderer を残して半透明の描画順を Unity に任せます。重なる板や窓は両眼で確認してください。',
    'Unlit/Transparent Cutout':'元の _Cutoff より小さいアルファ値だけを破棄します。境界値は残し、通過した画素の深度を書き込みます。葉やフェンスの輪郭を確認してください。',
    'Particles/Standard Unlit':'ライティングを使わない標準粒子です。フリップブックを使う場合は設定と頂点ストリームの一致を確認します。',
    'Particles/Standard Surface':'標準の照明付き粒子です。法線や、法線マップ使用時に必要な接線も含めて頂点ストリームを確認します。',
    'Skybox/6 Sided':'空の各面と背景の描画順を維持します。',
    'Skybox/Cubemap':'背景用キューブマップ、回転、露出を維持します。',
    'Skybox/Panoramic':'パノラマの投影と左右の画像設定を維持します。',
    'Skybox/Procedural':'空の色や太陽など、空の生成設定を維持します。',
    'UI/Default':'Canvas のマスク、クリッピング、重なり順を維持します。',
    'Sprites/Default':'スプライトの色と描画順を維持します。インスタンシング宣言があっても、SpriteRenderer はメッシュ用処理の対象外です。',
    'TextMeshPro/Distance Field':'距離フィールドを使った文字の輪郭、縁取り、マスクを維持します。',
    'TextMeshPro/Bitmap':'ビットマップの文字とアトラス、マスクを維持します。',
}


def route(n):
    if n in BASES: return 'native'
    if n not in STOCK: return 'keep'
    if n.startswith('Unlit/Transparent'): return 'alpha'
    if n.startswith('Unlit/'): return 'optimizer'
    if n.startswith('Particles/Standard '): return 'mesh'
    return 'keep'


def group(n):
    lower=n.lower()
    for prefix,family in [('hidden/ltspass_', 'lilToon'),('toon/toon','UTS'),('unitychantoonshader','UTS'),
            ("silent's cel","SCSS"),('xiexe/toon','XSToon'),('vrm','MToon'),('arktoon','Arktoon'),
            ('lit variants/','Graphlit / z3y'),('mobile/quest lite','Graphlit / z3y'),
            ('leviant','Leviant')]:
        if lower.startswith(prefix): return family
    for keyword,family in [('poiyomi','Poiyomi'),('liltoon','lilToon'),('filamented','Filamented'),
            ('light volume','VRC Light Volumes'),('orels1','orels1'),('unlitwf','UnlitWF'),('mochie','Mochie')]:
        if keyword in lower: return family
    return n.split('/')[0]


def custom_kind(n):
    if n.startswith('Hidden/ltspass_'): return '内部パス'
    if n.startswith('Hidden/'): return 'Hidden'
    if '/Internal/' in n or '/Debug/' in n: return '内部・確認用'
    return 'カスタム'


def keep_note(n):
    lower=n.lower()
    if n.startswith('Hidden/ltspass_'):
        return 'lilToon が参照する内部パスです。利用元の材質と参照関係を維持します。'
    if n.startswith('VRSL/'):
        return 'ステージ照明用の個別処理です。制御信号、投影、発光などの設定を保ちます。'
    if n.startswith('AudioLink/'):
        return '音に連動する処理や内部データの参照を保ちます。AudioLink の材質や表示設定は変えません。'
    if 'outline' in lower.replace('nooutline',''):
        return '輪郭線の描画や追加パスを元のまま維持します。'
    if n.startswith('Hidden/'):
        return '専用の非表示シェーダーです。利用元の材質と参照関係を維持します。'
    if 'particle' in lower:
        return '専用のパーティクル処理と合成を維持します。Unity 標準のメッシュ粒子向け設定は適用しません。'
    if 'skybox' in lower:
        return '背景の生成方法と描画順を維持します。'
    if 'transparent' in lower or 'fade' in lower:
        return '透明度の処理と描画順を維持します。透明用の変換対象は Unity 標準の Unlit 2 種です。'
    if EVIDENCE[n].get('grab_pass') or 'screenspace' in lower:
        return '画面の取得や合成を伴う専用処理と描画順を維持します。'
    if 'water' in lower or 'glass' in lower:
        return '水面やガラスの専用シェーダーが持つ反射と合成を保ちます。'
    if '/ui/' in lower or 'stenciler' in lower:
        return 'UI やマスクなど、重なり方に関わる専用設定を維持します。'
    if 'tessellation' in lower or 'foliage' in lower or 'wireframe' in lower:
        return '形状や頂点の専用処理を維持します。'
    return 'ソースで名前を確認しました。World Shaders はこの材質のインスタンシング設定を変更しません。'


def custom_note(n):
    family=group(n)
    return {
        'Poiyomi':'無料版で、ロックされていない元のシェーダー名だけが候補です。ロック済みの材質には手を加えません。',
        'VRC Light Volumes':'VRCLV のサンプル PBR をそのまま使います。ライトボリュームのサンプリング方法や照明の設定は変更しません。',
        'lilToon':'本体、カットアウト、Lite の名前を個別に判定します。輪郭線、毛皮、屈折などの特殊効果は元の設定を保ちます。',
        'orels1':'表記が一致するベースシェーダーが候補です。独自の派生版や特殊効果がある場合は変更しません。',
        'Mochie':'標準の材質設定と反射を維持します。透明や画面を使う特殊効果は変更しません。Standard は GrabPass が有効なら元のままにします。',
        'Filamented':'使用中の材質の反射モデルとパラメーターを保ちます。別のセットアップへの変換は行いません。',
        'UnlitWF':'不透明またはカットアウトの指定名が候補です。輪郭線などの特殊効果は変更しません。',
    }.get(family,'元のシェーダー名が一致する場合にだけ、材質と描画条件を調べます。')


def conditions(n,r):
    if r=='native':
        text='同じメッシュと材質を繰り返し使う MeshRenderer で、不透明またはカットアウトの描画が対象です。Unity で対応を確認できた場合だけ、複製した材質の GPU インスタンシングを有効にします。'
        if n in STOCK[:2]:
            text+=' Fade、Transparent、低 LOD のみの設定は変更しません。'
        return text
    if r=='alpha':
        name='Teleology/Unlit Transparent'+(' Cutout' if n.endswith('Cutout') else '')
        return f'{name} を使用します。テクスチャ、UV の倍率とオフセット、フォグを引き継ぎます。単眼と Single Pass Instanced 描画を想定しています。World Shaders からは固定壁を指定できます。変換後は Tools → Teleology → Hi-Z Probe の対象にもできます。'
    if r=='mesh':
        return 'Mesh モードでメッシュとサブメッシュが各 1 つ、対応する標準の頂点ストリームを使う場合に限ります。ビルボードや独自ストリームは変更しません。'
    if r=='optimizer':
        return 'World Shaders では変更しません。Optimizer で「解析する」を実行し、結果を確認して「別シーンに変換」を選びます。'
    return ''


def alpha_test(n):
    base='Cutout' if n.endswith('Cutout') else 'Transparent'
    stats=[TEST['checks'][base+'_'+mode] for mode in ['mono','SPI']]
    comparisons=sum(row['comparisons'] for row in stats)
    eyes=sum(row['eye_images'] for row in stats)
    cr=max(row['max_rgba_error'] for row in stats)
    zr=max(row['max_depth_error'] for row in stats)
    return f'<p class="test"><b>ソフトウェア描画</b>　{comparisons} 組、計 {eyes} 枚の比較で、RGBA の最大誤差は {cr:g}、深度の最大誤差は {zr:g} でした。</p>'


def row(n,idx):
    rec=INVENTORY['shaders'].get(n)
    scope='stock' if rec else 'custom'
    r=route(n)
    label,tool,explanation=ROUTES[r]
    provider=SOURCE[rec['source']] if rec else group(n)
    note=DESCRIPTIONS[n] if rec else custom_note(n) if r=='native' else keep_note(n)
    terms=conditions(n,r)
    if rec:
        tags=' / '.join(rec['render_type_tags']) or '指定なし'
        queue=' / '.join(rec['queue_tags']) or '明示なし'
        meta=f'''<dl><div><dt>RenderType</dt><dd>{esc(tags)}</dd></div>
        <div><dt>Queue タグ</dt><dd>{esc(queue)}</dd></div>
        <div><dt>元のインスタンシング宣言</dt><dd>{esc(DECLARATION[rec["instancing_source"]])}</dd></div></dl>'''
    else:
        evidence=DECLARATION.get(EVIDENCE.get(n,{}).get('instancing_source'))
        status=f'インスタンシングの宣言　{esc(evidence)}。' if evidence else ''
        eligibility='名前が完全に一致する場合だけ候補になります。導入済みの版と設定で判定が変わります。' if r=='native' else '調査したソースの記録です。自動変更の対象外です。'
        meta=f'<p class="meta">{status}{eligibility}</p>'
    aliases={'native':'インスタンシング GPU instancing 不透明 カットアウト MeshRenderer',
             'alpha':'透明 透過 SPI フォグ Hi-Z 壁 UV インスタンシング GPU カットアウト' if n.endswith('Cutout') else '透明 透過 SPI フォグ Hi-Z 壁 UV インスタンシング GPU 半透明',
             'mesh':'パーティクル 粒子 Mesh 頂点ストリーム GPU instancing',
             'optimizer':'無照明 固定 動的 GPU','keep':'維持 変更なし'}
    keywords=aliases[r]+' '+provider
    if not rec:
        keywords+=' '+custom_kind(n)+' カスタム'
        if n.startswith('VRSL/'): keywords+=' ステージ 照明'
        if n.startswith('AudioLink/'): keywords+=' 音 音楽'
        if 'particle' in n.lower(): keywords+=' パーティクル 粒子'
    for prefix,words in [('Skybox','空 スカイボックス 背景'),('VRChat/Mobile/Particles','パーティクル 粒子'),('Sprites','スプライト'),('TextMeshPro','TMP 文字 テキスト'),('Light Volume','VRCLV')]:
        if n.startswith(prefix): keywords+=' '+words
    alias=esc(keywords)
    number=f'{idx:02}'
    return f'''<details class="row {r}" data-route="{r}" data-scope="{scope}" data-keys="{alias}">
    <summary><span class="number">{number}</span><span class="subject"><strong>{esc(n)}</strong>
    <small>{esc(provider)}　<span>{'標準' if rec else esc(custom_kind(n))}</span></small></span>
    <span class="tag">{label}</span><i></i></summary>
    <div class="info"><h3>Tools → Teleology → {tool}</h3>
    <p>{explanation}{esc(note)}</p>{'<p>'+esc(terms)+'</p>' if terms else ''}
    {alpha_test(n) if r=='alpha' else ''}{meta}
    <button class="copy" type="button">シェーダー名をコピー</button></div></details>'''

TEMPLATE = r"""<!doctype html>
<html lang="ja">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta name="color-scheme" content="dark">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; img-src data:; base-uri 'none'; form-action 'none'">
<title>Teleology @VERSION@ · シェーダー対応表</title>
<style>
:root{--bg:#101715;--panel:#16201d;--line:#30403a;--mid:#8fa59b;--soft:#bbcfc5;--ink:#edf4ef;--lime:#d3f992;--mint:#7ee5c0;--blue:#a8d9fa;--lilac:#cbb9ff;--gold:#f7ce89}
*{box-sizing:border-box}
body{margin:0;color:var(--ink);background:var(--bg);font:15px/1.65 "Segoe UI","Yu Gothic UI","Hiragino Sans","Noto Sans CJK JP",system-ui,sans-serif;font-variant-numeric:tabular-nums}
main{max-width:1160px;margin:0 auto;padding:0 36px}
button,input{font:inherit;color:inherit;min-width:0}
button,summary,.file{cursor:pointer;transition:background-color .1s,color .1s}
button{border:0;background:transparent;text-align:inherit}
button:disabled{opacity:.5;cursor:default}
button:focus-visible,input:focus-visible,summary:focus-visible,.file:focus-within,a:focus-visible{outline:2px solid var(--lime);outline-offset:3px}
button:hover:not(:disabled),a:hover{color:var(--lime)}
[hidden]{display:none!important}
a{color:inherit;text-decoration:none}
p{margin:.35rem 0 .6rem}
code{font-family:Consolas,monospace;overflow-wrap:anywhere}
strong,b,h1,h2,h3{font-weight:650}
h1,h2,h3{margin:0;line-height:1.42}
h1{font-size:clamp(26px,3vw,37px);letter-spacing:.03em}
h2{font-size:17px}
h3{font-size:14px;color:var(--lime);letter-spacing:.01em}
header,nav,header div,.hero,.brand,.metahead,.status,.search,.file,.copy,.choice,.controls,.actions,.route,.bar,.tag,.sums{display:flex;align-items:center}
header,.hero,.metahead,.status,.route,.controls{justify-content:space-between}
header{padding:23px 0 20px;border-bottom:1px solid var(--line);gap:16px}
.brand{gap:11px;font-size:20px;letter-spacing:.015em}
.brand svg{color:var(--lime)}
.version,.eyebrow,.number,.stat small,.status,footer{color:var(--mid);font-size:12px}
.version{font-size:13px;font-weight:450;letter-spacing:.03em}
header nav{gap:24px;color:var(--soft);font-size:13px}
.hero{padding:33px 0 30px;gap:38px}
.hero p{margin:7px 0 0;color:var(--soft);font-size:14px}
.eyebrow{font-size:11px;letter-spacing:.14em;font-weight:650;color:var(--lime);margin-bottom:8px}
.stat{width:379px;max-width:100%}
.stat strong{font-size:14px}
.bar{height:5px;gap:3px;margin:11px 0 10px}
.bar i{height:100%;border-radius:2px;background:var(--tone)}
.active{--tone:var(--lime)}
.native{--tone:var(--mint)}
.alpha{--tone:var(--lilac)}
.mesh{--tone:var(--gold)}
.optimizer{--tone:var(--blue)}
.keep{--tone:#9cb0a7}
.sums{justify-content:space-between;gap:8px;color:var(--soft);font-size:12px}
.sums b{font-size:14px;color:var(--tone);padding-left:4px}
.wrap{display:grid;grid-template-columns:263px minmax(0,1fr);gap:30px;align-items:start}
aside,.guide{display:flex;flex-direction:column;gap:18px}
.guide,.filters{border:1px solid var(--line);background:var(--panel);border-radius:12px;padding:18px}
.filters{padding:15px 10px 10px}
.filters h2{padding:0 10px 10px;color:var(--soft);font-size:13px}
.route{gap:10px;width:100%;padding:8px 10px;border-radius:6px;font-size:14px}
.route[aria-pressed=true]{background:#283a32;color:var(--lime);font-weight:650}
.route b{margin-left:auto;font-size:13px;font-weight:500;opacity:.95}
.route:before,.tag:before{content:"";width:7px;height:7px;flex-shrink:0;display:inline-block;border-radius:50%;background:var(--tone)}
.guide{gap:0;font-size:13px;color:var(--soft);line-height:1.72}
.guide h2{color:var(--ink);font-size:15px}
.guide h3{margin-top:6px;font-size:13px}
.guide b{color:var(--ink)}
.guide ol{padding:0;list-style:none;counter-reset:step;margin:15px 0 2px}
.guide li{margin-bottom:13px;padding-left:31px;position:relative;counter-increment:step}
.guide li:before{content:counter(step);position:absolute;left:0;top:1px;background:#2a3930;color:var(--lime);width:21px;border-radius:50%;line-height:21px;text-align:center;font-size:12px;font-weight:650}
.guide code{color:var(--soft);font-size:12px}
.line{border-top:1px solid var(--line);padding-top:13px;margin-top:8px}
.file{display:flex;justify-content:center;gap:8px;position:relative;color:var(--lime);border:1px solid #738e62;border-radius:6px;padding:8px 6px;font-weight:600;margin-top:8px}
.file:hover{background:#20362a}
.file input{position:absolute;inset:0;opacity:0;width:100%;cursor:pointer}
#message{color:var(--lime);overflow-wrap:anywhere}
#message.error{color:#ffb29b}
.controls{gap:16px;flex-wrap:wrap}
.choice{gap:4px;padding:4px;border:1px solid var(--line);border-radius:9px;min-height:48px}
.choice button{font-size:13px;white-space:nowrap;border-radius:6px;padding:7px 11px}
.choice b{margin-left:6px;color:var(--mid);font-size:12px}
.choice [aria-pressed=true]{background:var(--lime);color:#132214}
.choice [aria-pressed=true] b,.choice [aria-pressed=true]:hover:not(:disabled){color:#274431}
.search{gap:10px;flex:1;min-width:220px;height:48px;border:1px solid #40584d;background:var(--panel);border-radius:9px;padding:0 12px;color:var(--soft)}
.search svg{flex-shrink:0}
.search input{background:transparent;border:0;color:var(--ink);flex:1;height:100%;font-size:15px}
.search input::placeholder{color:#95aba1}
.search input:focus-visible{outline:0}
.search:focus-within{border-color:var(--lime);box-shadow:0 0 0 1px var(--lime)}
kbd{color:var(--soft);padding:0 6px;border:1px solid #46594e;border-radius:4px;font:13px/20px monospace}
.status{gap:10px;min-height:52px;flex-wrap:wrap}
.status span{color:var(--soft);font-size:13px}
.status button,.actions button{font-size:13px;padding:6px 0;color:var(--soft)}
.actions{gap:18px;flex-wrap:wrap}
.actions button:hover{color:var(--lime)}
#used{display:flex;gap:5px;align-items:center;padding:7px 0;cursor:pointer}
input[type=checkbox]{accent-color:var(--lime)}
.list{border:1px solid var(--line);border-radius:12px;background:var(--panel)}
summary{list-style:none}
summary::-webkit-details-marker{display:none}
.row{border-bottom:1px solid var(--line)}
.row.last{border-bottom:0}
.row summary{display:grid;grid-template-columns:27px minmax(0,1fr) auto 13px;align-items:center;gap:13px;padding:12px 18px;position:relative}
.row summary:hover,.row[open] summary{background:#203029;border-radius:8px}
.row[open] summary{border-radius:8px 8px 0 0}
.row[open] strong{color:var(--lime)}
.number{font-family:Consolas,monospace}
.subject{min-width:0;line-height:1.4}
.subject strong{font-size:16px;overflow-wrap:anywhere;font-weight:600;letter-spacing:.008em}
.subject small{display:block;color:var(--mid);font-size:12px;margin-top:4px}
.subject em{color:var(--lime);font-style:normal;padding-left:9px;white-space:nowrap}
.tag{gap:7px;color:var(--tone);padding:4px 9px;border-radius:5px;font-size:12px;font-weight:600;background:color-mix(in srgb,var(--tone) 8%,transparent);white-space:nowrap}
.row summary i{height:7px;width:7px;border-right:1.5px solid var(--mid);border-bottom:1.5px solid var(--mid);transform:rotate(45deg);margin:0 auto 3px}
.row[open] summary i{transform:rotate(225deg);margin:3px auto 0}
.info{font-size:14px;color:var(--soft);padding:17px 30px 19px 54px}
.info p{line-height:1.85}
.info h3{margin:0 0 10px;color:var(--tone)}
dl{display:grid;grid-template-columns:1fr 1fr 1.4fr;gap:12px;border-top:1px solid var(--line);padding-top:12px;margin:14px 0;overflow-wrap:anywhere}
dt{font-size:12px;color:var(--mid)}
dd{margin:0;color:var(--ink);font-size:13px}
.test,.meta{font-size:13px;padding:9px 13px;border-left:2px solid var(--tone);background:#10171566}
.test b{color:var(--lilac)}
.copy{color:var(--ink);border:1px solid #44594f;font-size:12px;border-radius:5px;padding:5px 12px}
#empty{padding:32px;text-align:center;font-size:14px;color:var(--soft)}
#empty strong{font-size:16px;color:var(--ink)}
#empty button{color:var(--lime);text-decoration:underline;text-underline-offset:4px}
footer{border-top:1px solid var(--line);margin:36px 0 0;padding:20px 0 32px;font-size:13px}
footer b{color:var(--soft)}
footer a{color:var(--lime)}
footer p{max-width:90ch}
@media(min-width:961px){.wrap{position:relative}.toolbar{position:sticky;top:0;z-index:2;background:var(--bg);padding-top:10px;margin-top:-10px}}
@media(max-width:960px){main{padding:0 22px}.wrap{grid-template-columns:1fr;gap:15px}.hero{gap:20px}.stat{width:300px}.filters{display:flex;gap:5px;flex-wrap:wrap;padding:0;border:0;background:none}.route{width:auto;padding:6px 9px;font-size:13px;gap:6px;border:1px solid var(--line)}.filters h2{display:none}.guide{padding:14px 16px}.guide h3{margin:0}.guide ol{display:grid;grid-template-columns:repeat(3,1fr);gap:14px}.guide li{margin:0}.line{margin:9px 0 0;padding-top:9px}.import{display:grid;grid-template-columns:1fr auto;gap:10px;align-items:center}.file{min-width:192px;margin:0}.guide p{margin:2px 0}.guide.extra{display:none}.hero{padding:22px 0}.hero p{max-width:32em}aside{gap:14px}.wrap .filters{order:2}}
@media(max-width:700px){main{padding:0 16px}.hero{display:block}.eyebrow{letter-spacing:.085em}.hero p{font-size:13px}.stat{margin-top:15px;width:100%;padding:12px 0;border-block:1px solid var(--line)}.bar{margin:7px 0}.hero{padding-bottom:14px}header{padding:14px 0}header nav{gap:12px;font-size:12px}.brand{font-size:18px;gap:7px}.guide ol{display:block;margin-top:10px}.guide li{margin-bottom:9px}.import{display:block}.file{margin-top:10px}.controls{gap:9px}.choice{justify-content:space-around;width:100%;min-height:42px}.choice button{flex:1;text-align:center;padding:5px 3px}.search input{font-size:16px}.search kbd{display:none}.search{height:44px}.status{min-height:44px}.row summary{grid-template-columns:minmax(0,1fr) auto 12px;gap:8px;padding:12px}.number{display:none}.tag{font-size:11px;gap:5px;padding:4px 6px}.tag:before{width:5px;height:5px}.subject strong{font-size:14px}.info{padding:15px}.actions{gap:10px}dl{grid-template-columns:1fr 1fr}dl div:last-child{grid-column:1/-1}.route{font-size:12px;padding:5px 7px}.version{font-size:12px}.guide:has(.import){padding:12px}.guide ol{margin-bottom:0}.guide h2{font-size:14px}.status{gap:4px}footer{margin-top:22px}#empty{padding:20px}}
@media print{body{background:white;color:black}.toolbar,.filters,.import,header nav,.copy{display:none}.wrap{display:block}.row{break-inside:avoid}.info,.guide,.hero p,.subject small,header,footer,.tag,.tag:before,.guide b,.guide h2,.guide code{color:black!important}.list,.guide{background:white}}
</style>
</head>
<body>
<main id="top">
<header><div class="brand"><svg width="30" height="31" viewBox="0 0 32 32" aria-hidden="true"><path fill="currentColor" d="m16 1 15 8-15 8L1 9z"/><path fill="none" stroke="currentColor" stroke-linejoin="round" stroke-width="2.4" d="m2 16 14 7 14-7M2 23l14 7 14-7"/></svg><b>Teleology</b><span class="version">v@VERSION@</span></div>
<nav><a href="#usage">使い方</a><a href="#proof">検証範囲</a></nav></header>
<section class="hero">
<div><div class="eyebrow">VRCHAT　/　WINDOWS x64・DX11　/　UNITY 6 BUILT-IN</div>
<h1>シェーダー対応表</h1><p>World Shaders の登録表です。表にない材質も Auto Optimize で検査できます。</p></div>
<div class="stat"><div class="metahead"><strong>標準 22 種</strong><small>処理別の内訳</small></div>
<div class="bar" aria-hidden="true"><i class="active" style="flex:@NW@"></i><i class="optimizer" style="flex:@NO@"></i><i class="keep" style="flex:@NK@"></i></div>
<div class="sums"><span class="active">World Shaders <b>@NW@</b></span><span class="optimizer">Optimizer <b>@NO@</b></span><span class="keep">変更なし <b>@NK@</b></span></div>
<div class="metahead line"><strong>カスタム @NC@ 種</strong><small>内部パスを含む</small></div>
<div class="bar" aria-hidden="true"><i class="native" style="flex:@NA@"></i><i class="keep" style="flex:@NH@"></i></div>
<div class="sums"><span class="native">一括描画の候補 <b>@NA@</b></span><span class="keep">変更なし <b>@NH@</b></span></div>
</div></section>
<div class="wrap"><aside>
<nav class="filters" aria-label="処理で絞り込む"><h2>処理で絞り込む</h2>@ROUTES@</nav>
<section id="usage" class="guide"><h2>Unity での使い方</h2>
<h3>Tools → Teleology → Auto Optimize</h3>
<p>未登録の材質や単体メッシュも検査します。任意で再生中に Frame Sample の A を測定し、停止後の計算に反映できます。<b>解析</b>で確認し、<b>複製で検査して適用</b>を選びます。色と深度に差が出たら、次の候補があるときは自動で再検査します。実際の採否は Build.txt で確認してください。</p>
<h3 class="line">Tools → Teleology → World Shaders</h3>
<ol><li>初期状態は<b>シーン全体</b>。絞り込むときは親オブジェクトを指定します。</li>
<li><b>解析</b>を実行し、候補と理由を確認します。<b>一覧を保存</b>で解析だけの Report.txt も作れます。</li>
<li><b>対象と外部制御を確認し、別シーンで試す</b>にチェックを入れ、<b>複製シーンに適用</b>します。</li></ol>
<p>結果は <code>Assets/TeleologyBuilds</code> 内に保存されます。任意で Scene ビューの視点から変換前後と差分の PNG も保存できます。</p>
<div class="line import"><div><b>シーンでの使用数を確認</b><p>読み込んだファイルは外部に送信されません。</p></div>
<label class="file"><svg width="17" height="17" viewBox="0 0 20 20" fill="none" stroke="currentColor" stroke-width="1.5" aria-hidden="true"><path d="M2 17V5h6l2 2h8v10H2zm0-8h16"/></svg>Plan.txt / Report.txt を開く<input type="file" id="report" accept=".txt,text/plain"></label></div>
<div id="message" role="status"></div>
<div class="actions" id="using" hidden><label id="used"><input id="inUse" type="checkbox">使用中のみ</label><button id="discard">解除</button></div>
</section>
<section class="guide extra"><h2>元の描画を保つ条件</h2><p>同じメッシュと材質でも、レイヤーや描画順の違いでグループが分かれます。標準の最小件数は @MIN@ 件です。</p>
<p>スクリプトからの参照や特殊効果、非対応の設定を検出した場合は変更しません。該当する理由は Report.txt に記載されます。</p></section>
</aside>
<section aria-label="シェーダー一覧" class="results">
<div class="toolbar"><div class="controls">
<label class="search"><svg width="18" height="18" viewBox="0 0 22 22" fill="none" stroke="currentColor" stroke-width="2" aria-hidden="true"><circle cx="9" cy="9" r="7"/><path d="m14 14 7 7"/></svg>
<input id="q" aria-label="シェーダー名や用途で検索" placeholder="シェーダー名や用途で検索" type="search" autocomplete="off" spellcheck="false"><kbd>/</kbd></label>
<nav class="choice" aria-label="種類で絞り込む">
<button data-scope="all" aria-pressed="true">すべて<b>@N@</b></button><button data-scope="stock" aria-pressed="false">標準<b>22</b></button><button data-scope="custom" aria-pressed="false">カスタム<b>@NC@</b></button>
</nav></div>
<div class="status"><span id="status" role="status">@N@ 件</span><div class="actions"><button id="reset" hidden>絞り込みを解除</button><button id="expand">すべて開く</button></div></div></div>
<div class="list" id="list">
@ROWS@
<div id="empty" hidden><strong>一致するシェーダーがありません</strong>
<p>未登録のシェーダーは Auto Optimize の構造解析で確認してください。GPU Particle Volumes は専用ツールで扱います。</p><button id="showall">一覧に戻る</button></div>
</div></section></div>
<footer id="proof"><div class="metahead"><b>検証範囲と制限</b><a href="#top">先頭に戻る ↑</a></div>
<p>Unity @UNITY@、TextMeshPro、VRChat SDK @SDK@ のソースで、標準 22 種の名前を照合しました。World Shaders のカスタム欄は @NC@ 種のうち @NA@ 種を名前の完全一致で検査し、残りの @NH@ 種は変更しません。内部パスと非表示のシェーダーも集計しています。@PROOF@インスタンシング宣言は別の描画パイプラインにだけ存在する場合があります。今回調査した外部パッケージは別途導入してください。LTCGI と有料版は対象外です。</p>
<p>0.13.0 では既知の名称にもソース・依存関係・描画パスの検査を行います。表は候補の一覧です。最終判定は対象シーンの解析結果で確認してください。</p><p>元のシェーダーによる一括描画と透明変換では、同じ描画条件が既定で @MIN@ 件以上必要です。固定壁を使った透明変換には例外があります。制御スクリプトや特殊効果を検出した材質は変更しません。World Shaders ではロック済みの Poiyomi と未登録のシェーダーは元の描画を維持します。Auto Optimize では未知の材質のうち、構造と描画の検査を通ったものを処理できます。</p>
<p>MToon 10 の基本パスは単眼と両眼で比較しました。MatCap Lit ではプローブごとに遮蔽が変わる場合に差が出たため、該当する候補を外します。透明 2 種はソフトウェア描画で @CMP@ 組、計 @EYES@ 枚を比較しました。描画順とインスタンスの組み合わせはテスト側で指定しています。Unity と VRChat の実機動作、実際のバッチ数、FPS は未検証です。World Shaders で Udon の処理は追加されません。</p>
<p>外部制御の自動検出には限界があります。必要な材質は「変更しない材質」に指定してください。複製先にも同じ Blueprint ID が残るため、アップロード先に注意してください。</p>
<p>GPU Particle Volumes は <b>Tools → Teleology → GPU Particle Volumes</b> を使います。標準 Particle System 用の設定とは別です。</p>
</footer>
</main>
<script>
'use strict';
const $=selector=>document.querySelector(selector), all=selector=>Array.from(document.querySelectorAll(selector));
const rows=all('.row'), routes=all('button[data-route]'), scopes=all('button[data-scope]'), q=$('#q');
const normalize=value=>value.normalize('NFKC').toLowerCase().replace(/[\s/_.()-]+/g,'');
const state={scope:'all',route:'all',report:null,customBlock:false};
let active=[];
for(const row of rows){
 row.shader=row.querySelector('strong').textContent;
 row.search=normalize([row.shader,row.dataset.keys,row.querySelector('.tag').textContent,row.querySelector('h3').textContent].join(' '));
 row.addEventListener('toggle',updateExpand);
}
function updateExpand(){
 const opened=active.length>0 && active.every(row=>row.open);
 $('#expand').textContent=opened?'すべて閉じる':'すべて開く';
 $('#expand').disabled=!active.length;
}
function filter(){
 const terms=q.value.trim().split(/\s+/u).map(normalize).filter(Boolean);
 const counts={all:0}, totals={all:0};
 active=[];
 for(const row of rows){
  const {scope,route}=row.dataset;
  const hit=terms.every(t=>(t==='透明'?row.search.replaceAll('不透明',''):row.search).includes(t));
  const used=!$('#inUse').checked || (state.report?.get(row.shader)||0)>0;
  const okScope=state.scope==='all'||scope===state.scope;
  const okRoute=state.route==='all'||route===state.route;
  if(hit&&okScope&&used){counts.all++;counts[route]=(counts[route]||0)+1}
  if(hit&&okRoute&&used){totals.all++;totals[scope]=(totals[scope]||0)+1}
  row.hidden=!(hit&&okRoute&&okScope&&used);
  row.classList.remove('last');
  if(!row.hidden)active.push(row);
 }
 if(active.length)active[active.length-1].classList.add('last');
 for(const button of routes){
  const id=button.dataset.route;
  button.setAttribute('aria-pressed',String(state.route===id));
  button.querySelector('b').textContent=counts[id]||0;
 }
 for(const button of scopes){
  const id=button.dataset.scope;
  button.setAttribute('aria-pressed',String(state.scope===id));
  button.querySelector('b').textContent=totals[id]||0;
 }
 $('#status').textContent=active.length+' / '+rows.length+' 件';
 $('#reset').hidden=!(q.value||state.scope!=='all'||state.route!=='all'||$('#inUse').checked);
 $('#empty').hidden=!!active.length;
 updateExpand();
}
function reset(){
 state.route='all';state.scope='all';q.value='';$('#inUse').checked=false;filter();q.focus();
}
$('#showall').onclick=$('#reset').onclick=reset;
$('#expand').onclick=()=>{
 const open=active.some(r=>!r.open);
 active.forEach(r=>r.open=open);updateExpand();
};
routes.forEach(b=>b.onclick=()=>{state.route=b.dataset.route;filter()});
scopes.forEach(b=>b.onclick=()=>{
 state.scope=b.dataset.scope;
 if(state.scope==='custom'&&!state.customBlock)$('#inUse').checked=false;
 filter();
});
q.oninput=filter;
document.addEventListener('keydown',e=>{
 if(e.key==='/'&&e.target!==q&&!e.ctrlKey&&!e.altKey&&!e.metaKey){e.preventDefault();q.focus();q.select()}
 if(e.key==='Escape'&&e.target===q){q.value='';filter()}
});
for(const b of all('.copy'))b.onclick=async()=>{
 const row=b.closest('.row'),node=row.querySelector('strong');
 try{
  await navigator.clipboard.writeText(row.shader);
  b.textContent='コピーしました';
 }catch(_){
  const range=document.createRange();range.selectNodeContents(node);
  const selection=window.getSelection();selection.removeAllRanges();selection.addRange(range);
  let result=false;try{result=document.execCommand('copy')}catch(_){}
  b.textContent=result?'コピーしました':'選択した名前をコピーしてください';
 }
 setTimeout(()=>b.textContent='シェーダー名をコピー',2200);
};
function showReport(report,customBlock=false,other=0){
 state.report=report;
 state.customBlock=customBlock;
 $('#using').hidden=!report;
 for(const row of rows){
  row.querySelector('em')?.remove();
  if(!report||!report.has(row.shader))continue;
  const note=document.createElement('em');
  note.textContent=report.get(row.shader).toLocaleString('ja-JP')+' 件';
  row.querySelector('small').append(note);
 }
 const message=$('#message');
 message.className='';
 if(report){
  const values=[...report.values()];
  const n=kind=>rows.filter(r=>r.dataset.scope===kind && (report.get(r.shader)||0)>0).length;
  message.textContent='標準 '+n('stock')+' 種'+(customBlock?'、カスタム '+n('custom')+' 種':'')+' を使用。掲載分は計 '+values.reduce((x,y)=>x+y,0).toLocaleString('ja-JP')+' スロット。'+(other?' 掲載外 '+other+' 種。':'')+(customBlock?'':' カスタム集計なし。');
  state.scope=customBlock?'all':'stock';state.route='all';q.value='';
 }else{message.textContent='';state.scope='all'}
 $('#inUse').checked=false;
 filter();
}
let reportRevision=0;
$('#discard').onclick=()=>{reportRevision++;showReport(null)};
$('#inUse').onchange=()=>{
 if($('#inUse').checked&&!state.customBlock)state.scope='stock';
 filter();
};
$('#report').onchange=async e=>{
 const file=e.target.files[0];e.target.value='';
 if(!file)return;
 const revision=++reportRevision;
 try{
  // Keep counts only. Do not display object paths, material data or
  // arbitrary names from user files. Older standard-only reports still work.
  const text=await file.slice(0,1048576).text();
  if(revision!==reportRevision)return;
  const lines=text.split(/\r?\n/);
  const stock=new Set(rows.filter(r=>r.dataset.scope==='stock').map(r=>r.shader));
  const report=new Map(), custom=new Map();
  const parse=line=>line.match(/^\s*([0-9]{1,10})\s+(.+?)\s*$/);
  let i=0;
  for(;i<lines.length&&report.size<stock.size;i++){
   const match=parse(lines[i]);
   if(!match||!stock.has(match[2]))continue;
   if(report.has(match[2]))throw new Error('duplicate');
   report.set(match[2],Number(match[1]));
  }
  if(report.size!==stock.size)throw new Error('incomplete');
  while(i<lines.length&&!lines[i].trim())i++;
  const customBlock=lines[i]?.trim().startsWith('カスタムの使用数')||false;
  if(customBlock){
   for(i++;i<lines.length&&lines[i].trim();i++){
    const match=parse(lines[i]);
    if(!match||stock.has(match[2])||custom.has(match[2]))throw new Error('custom count');
    custom.set(match[2],Number(match[1]));
   }
   if(i===lines.length)throw new Error('incomplete');
   for(const row of rows)if(row.dataset.scope==='custom'){
    report.set(row.shader,custom.get(row.shader)||0);
    custom.delete(row.shader);
   }
  }
  showReport(report,customBlock,[...custom.values()].filter(x=>x>0).length);
 }catch(_){
  if(revision!==reportRevision)return;
  showReport(null);
  $('#message').className='error';
  $('#message').textContent='使用数の集計を読み取れません。Auto Optimize の Plan.txt または World Shaders の Report.txt を指定してください。';
 }
};
filter();
</script>
</body>
</html>
"""


def make():
    names=STOCK+CUSTOM
    counts=Counter(route(n) for n in STOCK)
    buttons=[]
    for r,label in [('all','すべての処理')]+[(r,info[0]) for r,info in ROUTES.items()]:
        code='active' if r=='all' else r
        n=len(names) if r=='all' else sum(route(name)==r for name in names)
        buttons.append(f'<button class="route {code}" data-route="{r}" aria-pressed="{str(r=="all").lower()}">{label}<b>{n}</b></button>')
    minimum=re.search(r'\bMinimum\s*=\s*(\d+)',(ROOT/'Assets/Teleology/Editor/WorldShaders.cs').read_text(encoding='utf-8-sig'))[1]
    evidence=f'公開ソースの調査対象は {SURVEY["repositories"]} リポジトリです。' if SURVEY.get('repositories') else ''
    values=dict(VERSION=VERSION,NC=len(CUSTOM),NA=len(CANDIDATES),NH=len(CUSTOM)-len(CANDIDATES),
                PROOF=evidence,N=len(names),NW=counts['native']+counts['mesh']+counts['alpha'],
                NO=counts['optimizer'],NK=counts['keep'],MIN=minimum,
                UNITY=esc(INVENTORY['unity']),SDK=esc(INVENTORY['version']),
                CMP=TEST['comparisons'],EYES=TEST['eye_images'],
                ROUTES=''.join(buttons),ROWS='\n'.join(row(n,i+1) for i,n in enumerate(names)))
    return re.sub(r'@([A-Z]+)@',lambda m:str(values[m[1]]),TEMPLATE)


if __name__=='__main__':
    out=ROOT/f'Teleology-{VERSION}-shaders.html'
    out.write_text(make(),encoding='utf-8')
    print(f'{out.name}  {len(STOCK)} standard, {len(CUSTOM)} custom ({len(CANDIDATES)} candidates)')
