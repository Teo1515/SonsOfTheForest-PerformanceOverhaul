"""Generates the README images (SVG): download buttons and performance charts, EN + RU, light + dark.
   python -I tools/make_readme_assets.py   -> docs/assets/*.svg
Data: docs/BENCHMARKS.md (T11, RTX 4090, 2560x1440, same scene, window in focus) and T8 (0.5.1 micro-stutter fix).
Chart colours: dataviz reference palette slots 1-2 (validated light #fff and dark #0d1117; orange < 3:1 on light -> every bar is labelled)."""
import os
from xml.sax.saxutils import escape

OUT = os.path.join(os.path.dirname(__file__), '..', 'docs', 'assets')
os.makedirs(OUT, exist_ok=True)
FONT = "Segoe UI, -apple-system, Helvetica, Arial, sans-serif"

THEMES = {
    'light': dict(text='#1f2328', text2='#59636e', grid='#d1d9e0', axis='#8c959f', s1='#257de0', s2='#f47230'),
    'dark': dict(text='#e6edf3', text2='#9198a1', grid='#30363d', axis='#656c76', s1='#338ced', s2='#e76624'),
}

T = {
    'en': dict(
        fps_title='Frames per second — higher is better',
        fps_sub='RTX 4090 · 2560×1440 · same scene, static camera, window in focus',
        engine='Rendered by the game', shown='Shown on screen',
        modes=['Off', 'AMD FSR FG', 'NVIDIA DLSS FG'],
        p99_title='Frame time p99 — lower is better', p99_unit='ms',
        p99_sub='same runs · 99 % of frames are faster than this',
        st_title='Frame-time spikes per minute — lower is better',
        st_sub='NVIDIA DLSS FG, 180 s · the 0.5.0 once-per-second stutter is gone in 0.5.1',
        st_modes=['0.5.0', '0.5.1 and newer', 'Game without the mod'],
        dl='DOWNLOAD', dl_sub='v0.6.0 Beta 2 · Windows 10/11 · ZIP 65 MB',
        rel='All files of the release', rel_sub='EXE · SHA256SUMS · docs · screenshots'),
    'ru': dict(
        fps_title='Кадров в секунду — больше лучше',
        fps_sub='RTX 4090 · 2560×1440 · одна и та же сцена, камера неподвижна, окно активно',
        engine='Рисует игра', shown='Выводится на экран',
        modes=['Выкл.', 'AMD FSR FG', 'NVIDIA DLSS FG'],
        p99_title='Время кадра p99 — меньше лучше', p99_unit='мс',
        p99_sub='те же прогоны · 99 % кадров быстрее этого значения',
        st_title='Скачков времени кадра в минуту — меньше лучше',
        st_sub='NVIDIA DLSS FG, 180 с · микрофриз раз в секунду из 0.5.0 исправлен в 0.5.1',
        st_modes=['0.5.0', '0.5.1 и новее', 'Игра без мода'],
        dl='СКАЧАТЬ', dl_sub='v0.6.0 Beta 2 · Windows 10/11 · ZIP 65 МБ',
        rel='Все файлы релиза', rel_sub='EXE · SHA256SUMS · документы · скриншоты'),
}


def num(v, lang):
    s = f'{v:.1f}'
    return s.replace('.', ',') if lang == 'ru' else s


def bar_up(x, y, w, h, r=4):
    """vertical bar, rounded data end (top), square at the baseline"""
    r = min(r, h, w / 2)
    return (f'M{x:.1f},{y + h:.1f} V{y + r:.1f} Q{x:.1f},{y:.1f} {x + r:.1f},{y:.1f} H{x + w - r:.1f} '
            f'Q{x + w:.1f},{y:.1f} {x + w:.1f},{y + r:.1f} V{y + h:.1f} Z')


def bar_right(x, y, w, h, r=4):
    """horizontal bar, rounded data end (right), square at the baseline"""
    r = min(r, w, h / 2)
    return (f'M{x:.1f},{y:.1f} H{x + w - r:.1f} Q{x + w:.1f},{y:.1f} {x + w:.1f},{y + r:.1f} V{y + h - r:.1f} '
            f'Q{x + w:.1f},{y + h:.1f} {x + w - r:.1f},{y + h:.1f} H{x:.1f} Z')


def svg(w, h, body, title):
    return (f'<svg xmlns="http://www.w3.org/2000/svg" width="{w}" height="{h}" viewBox="0 0 {w} {h}" role="img" '
            f'aria-label="{escape(title)}" font-family="{FONT}">\n<title>{escape(title)}</title>\n{body}\n</svg>\n')


def chart_fps(lang, th):
    c, t = THEMES[th], T[lang]
    W, H = 760, 400
    left, right, top, bottom = 56, 20, 104, 64
    pw, ph = W - left - right, H - top - bottom
    ymax = 200
    data = [(81.6, 81.6), (77.1, 154.1), (81.3, 162.5)]
    mult = ['×1,00' if lang == 'ru' else '×1.00', '×2,00' if lang == 'ru' else '×2.00', '×2,00' if lang == 'ru' else '×2.00']
    o = []
    o.append(f'<text x="0" y="22" font-size="19" font-weight="600" fill="{c["text"]}">{escape(t["fps_title"])}</text>')
    o.append(f'<text x="0" y="44" font-size="13" fill="{c["text2"]}">{escape(t["fps_sub"])}</text>')
    # legend (always present for 2 series)
    lx = 0
    for col, lab in ((c['s1'], t['engine']), (c['s2'], t['shown'])):
        o.append(f'<rect x="{lx}" y="62" width="14" height="14" rx="3" fill="{col}"/>')
        o.append(f'<text x="{lx + 20}" y="74" font-size="13" fill="{c["text"]}">{escape(lab)}</text>')
        lx += 28 + len(lab) * 7.6
    for v in range(0, ymax + 1, 50):
        y = top + ph - v / ymax * ph
        o.append(f'<line x1="{left}" y1="{y:.1f}" x2="{W - right}" y2="{y:.1f}" stroke="{c["grid"] if v else c["axis"]}" stroke-width="1"/>')
        o.append(f'<text x="{left - 8}" y="{y + 4:.1f}" font-size="12" text-anchor="end" fill="{c["text2"]}">{v}</text>')
    gw = pw / len(data)
    bw = 64
    for i, (eng, shown) in enumerate(data):
        gx = left + gw * i + gw / 2
        for j, (v, col) in enumerate(((eng, c['s1']), (shown, c['s2']))):
            x = gx - bw - 1 if j == 0 else gx + 1          # 2 px surface gap between the pair
            hh = v / ymax * ph
            y = top + ph - hh
            o.append(f'<path d="{bar_up(x, y, bw, hh)}" fill="{col}"><title>{escape(t["modes"][i])}: '
                     f'{escape(t["engine"] if j == 0 else t["shown"])} {num(v, lang)}</title></path>')
            o.append(f'<text x="{x + bw / 2:.1f}" y="{y - 7:.1f}" font-size="14" font-weight="600" text-anchor="middle" '
                     f'fill="{c["text"]}">{num(v, lang)}</text>')
        o.append(f'<text x="{gx:.1f}" y="{top + ph + 22}" font-size="14" font-weight="600" text-anchor="middle" fill="{c["text"]}">'
                 f'{escape(t["modes"][i])}</text>')
        o.append(f'<text x="{gx:.1f}" y="{top + ph + 41}" font-size="12.5" text-anchor="middle" fill="{c["text2"]}">{mult[i]}</text>')
    return svg(W, H, '\n'.join(o), t['fps_title'])


def chart_hbar(lang, th, title, sub, labels, values, unit, xmax, step):
    c = THEMES[th]
    W, rowh, top = 760, 46, 70
    left, right = 190, 70
    H = top + rowh * len(values) + 34
    pw = W - left - right
    o = [f'<text x="0" y="22" font-size="19" font-weight="600" fill="{c["text"]}">{escape(title)}</text>',
         f'<text x="0" y="44" font-size="13" fill="{c["text2"]}">{escape(sub)}</text>']
    base = top + rowh * len(values)
    v = 0
    while v <= xmax + 1e-9:
        x = left + v / xmax * pw
        o.append(f'<line x1="{x:.1f}" y1="{top - 6}" x2="{x:.1f}" y2="{base}" stroke="{c["grid"] if v else c["axis"]}" stroke-width="1"/>')
        o.append(f'<text x="{x:.1f}" y="{base + 18}" font-size="12" text-anchor="middle" fill="{c["text2"]}">{num(v, lang).rstrip("0").rstrip(",.") or "0"}</text>')
        v += step
    for i, (lab, val) in enumerate(zip(labels, values)):
        y = top + rowh * i + 8
        bh = rowh - 18
        w = max(val / xmax * pw, 2)
        o.append(f'<text x="{left - 12}" y="{y + bh / 2 + 5:.1f}" font-size="14" text-anchor="end" fill="{c["text"]}">{escape(lab)}</text>')
        o.append(f'<path d="{bar_right(left, y, w, bh)}" fill="{c["s1"]}"><title>{escape(lab)}: {num(val, lang)} {unit}</title></path>')
        o.append(f'<text x="{left + w + 8:.1f}" y="{y + bh / 2 + 5:.1f}" font-size="14" font-weight="600" fill="{c["text"]}">'
                 f'{num(val, lang)}{(" " + unit) if unit else ""}</text>')
    return svg(W, H, '\n'.join(o), title)


def button(lang, kind):
    t = T[lang]
    if kind == 'dl':
        W, H = 420, 84
        g1, g2, label, sub = '#d24a3d', '#a8322a', t['dl'], t['dl_sub']
        icon = ('<g transform="translate(34,42)" fill="none" stroke="#fff" stroke-width="4" stroke-linecap="round" stroke-linejoin="round">'
                '<path d="M0,-16 V8"/><path d="M-10,-2 L0,8 L10,-2"/><path d="M-14,14 H14"/></g>')
    else:
        W, H = 420, 84
        g1, g2, label, sub = '#22382a', '#16241b', t['rel'], t['rel_sub']
        icon = ('<g transform="translate(34,42)" fill="none" stroke="#d9a441" stroke-width="3.5" stroke-linecap="round" stroke-linejoin="round">'
                '<rect x="-13" y="-15" width="26" height="30" rx="3"/><path d="M-7,-6 H7 M-7,1 H7 M-7,8 H3"/></g>')
    body = (f'<defs><linearGradient id="g" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="{g1}"/>'
            f'<stop offset="1" stop-color="{g2}"/></linearGradient></defs>'
            f'<rect x="1" y="1" width="{W - 2}" height="{H - 2}" rx="14" fill="url(#g)" stroke="#d9a441" stroke-opacity="0.55" stroke-width="2"/>'
            f'{icon}'
            f'<text x="66" y="40" font-size="{27 if kind == "dl" else 22}" font-weight="700" letter-spacing="1.5" fill="#ffffff">{escape(label)}</text>'
            f'<text x="67" y="63" font-size="14" fill="#f3e9d2" fill-opacity="0.92">{escape(sub)}</text>')
    return svg(W, H, body, label + ' — ' + sub)


def write(name, text):
    with open(os.path.join(OUT, name), 'w', encoding='utf-8', newline='\n') as f:
        f.write(text)


for lang in ('en', 'ru'):
    t = T[lang]
    write(f'download_{lang}.svg', button(lang, 'dl'))
    write(f'release_{lang}.svg', button(lang, 'rel'))
    for th in ('light', 'dark'):
        write(f'chart_fps_{lang}_{th}.svg', chart_fps(lang, th))
        write(f'chart_p99_{lang}_{th}.svg', chart_hbar(lang, th, t['p99_title'], t['p99_sub'], t['modes'], [15.9, 17.9, 15.9], t['p99_unit'], 20, 5))
        write(f'chart_stutter_{lang}_{th}.svg', chart_hbar(lang, th, t['st_title'], t['st_sub'], t['st_modes'], [60.3, 2.3, 2.7], '', 70, 10))
print('written:', sorted(os.listdir(OUT)))
