"""把錄製的時間軸合成教學影片：版面、游標、標示、旁白與字幕。

用法：python3 docs/tutorial/compose.py <錄製資料夾> <輸出資料夾> [--chapters 2,3] [--voice "Meijia (Premium)" | --voice-dir <資料夾>]
      加上 --join 把輸出資料夾裡的各章接成完整版；加上 --stills 輸出操作手冊用的截圖，不合成影片。
      Windows 版的每一次執行都要加 --edition "Windows 版"，左側的標題與完整版的檔名才會標示。

需要 Python 3.10 以上、Pillow、numpy、ffmpeg 與 macOS（字型與語音）。
預設使用 macOS 內建的語音，公開影片前請自行確認 Apple 的授權條款。
要改用其他旁白時，用 --voice-dir 指定錄音，檔名是旁白內容的代碼，見 --list-lines。
"""
import argparse, hashlib, json, math, re, subprocess, sys, wave
from concurrent.futures import ThreadPoolExecutor
from functools import lru_cache
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont

W, H, FPS, RATE = 1920, 1080, 30, 48000
SIDE = 384                                  # 左側章節欄的寬度
TEAL, TEAL_DARK, ORANGE = (18, 94, 90), (10, 60, 58), (242, 140, 40)
INK, MUTED, STAGE = (24, 40, 40), (92, 112, 110), (232, 239, 238)
TITLE_BAR = 30                              # 視窗標題列，和內容用同一個比例縮放
ROOT = Path(__file__).resolve().parents[2]
PRONUNCIATION = json.loads((Path(__file__).parent / "pronunciation.json").read_text("utf-8"))


# ---------- 文字 ----------

@lru_cache
def font_path():
    candidates = sorted(Path("/System/Library/AssetsV2").glob("com_apple_MobileAsset_Font*/*.asset/AssetData/PingFang.ttc"))
    if not candidates:
        sys.exit("找不到蘋方字型")
    return str(candidates[-1])


@lru_cache
def font(size, weight="Regular"):
    for index in range(40):
        try:
            candidate = ImageFont.truetype(font_path(), size, index=index)
        except OSError:
            break
        if candidate.getname() == ("PingFang TC", weight):
            return candidate
    sys.exit(f"找不到 PingFang TC {weight}")


def wrap(text, face, width):
    """中文逐字換行，標點不放在行首，英數字不拆開。"""
    if "\n" in text:
        return [line for part in text.split("\n") for line in wrap(part, face, width)]
    lines, line = [], ""
    for token in re.findall(r"[A-Za-z0-9_./:%+-]+|.", text):
        if line and face.getlength(line + token) > width and token not in "，。、；：？！）」』":
            lines.append(line)
            line = ""
        line += token
    return lines + [line] if line else lines


def cues(caption, limit=27):
    """把一句旁白切成一行放得下的字幕。"""
    parts = [part for part in re.split(r"(?<=[，。；：？！])", caption) if part]
    result = []
    for part in parts:
        if result and len(result[-1]) + len(part) <= limit and not result[-1].endswith(("。", "？", "！")):
            result[-1] += part
        else:
            result.append(part)
    return [cue.rstrip("，。；：") for cue in result]


def spoken(caption):
    """旁白的讀法。字幕照實際名稱寫，讀法另外對照。"""
    for written, read in PRONUNCIATION:
        caption = re.sub(written, read, caption)
    return re.sub(r"[「」『』]", "", caption)


# ---------- 聲音 ----------

def line_key(text):
    return hashlib.sha256(text.encode("utf-8")).hexdigest()[:12]


def narrate(text, args, cache):
    """回傳單聲道 float32 樣本，頭尾靜音已去除。"""
    key = line_key(text)
    if args.voice_dir:
        source = next((path for path in Path(args.voice_dir).glob(key + ".*")), None)
        if source is None:
            sys.exit(f"缺少旁白 {key}：{text}")
    else:
        source = cache / f"{line_key(args.voice + str(args.rate))}-{key}.aiff"
        if not source.exists():
            subprocess.run(["say", "-v", args.voice, "-r", str(args.rate), "-o", str(source), text], check=True)
    raw = subprocess.run(["ffmpeg", "-v", "error", "-i", str(source), "-ac", "1", "-ar", str(RATE), "-f", "f32le", "-"], capture_output=True, check=True).stdout
    samples = np.frombuffer(raw, np.float32)
    loud = np.flatnonzero(np.abs(samples) > 0.004)
    return samples[max(0, loud[0] - 1200): loud[-1] + 3600] if len(loud) else samples


# ---------- 圖形 ----------

def rounded(draw, box, radius, **style):
    draw.rounded_rectangle([round(value) for value in box], radius, **style)


@lru_cache
def cursor_image(windows=False):
    """Mac 是黑色白邊的箭頭，Windows 是白色黑邊。"""
    inside, edge = ((255, 255, 255, 255), (20, 20, 20, 255)) if windows else ((20, 20, 20, 255), (255, 255, 255, 255))
    scale, size = 4, 40
    image = Image.new("RGBA", (size * scale, size * scale))
    points = [(4, 3), (4, 29), (10.5, 23.2), (14.8, 33), (19.6, 31), (15.4, 21.4), (24, 21.4)]
    draw = ImageDraw.Draw(image)
    shape = [(x * scale, y * scale) for x, y in points]
    draw.polygon(shape, fill=inside)
    draw.line(shape + [shape[0], shape[1]], fill=edge, width=2 * scale + 1 - windows * 3, joint="curve")
    shadow = Image.new("RGBA", image.size)
    shadow.paste((0, 0, 0, 90), (0, 0), image.split()[3])
    shadow = shadow.filter(ImageFilter.GaussianBlur(5))
    base = Image.new("RGBA", image.size)
    base.alpha_composite(shadow, (4, 6))
    base.alpha_composite(image)
    return base.resize((size, size), Image.LANCZOS)


@lru_cache
def app_icon(size):
    return Image.open(ROOT / "src/EzAccounting.Desktop/Assets/AppIcon.png").convert("RGBA").resize((size, size), Image.LANCZOS)


def windows_title_bar(image, width, bar, title, resizable=True):
    """Windows 11 的標題列：左邊是圖示與標題，右邊是最小化、最大化與關閉；不能調整大小的視窗只有關閉。"""
    draw = ImageDraw.Draw(image)
    draw.rectangle((0, 0, width, bar - 1), fill=(243, 243, 243))
    size, ink = round(bar * 0.5), (26, 26, 26)
    image.paste(app_icon(size), (round(bar * 0.38), round((bar - size) / 2)), app_icon(size))
    draw.text((bar * 1.14, bar / 2), title, font=font(round(bar * 0.42)), fill=ink, anchor="lm")
    half, line, step = bar * 0.16, max(1, round(bar / 28)), bar * 1.44
    x, y = width - step / 2, bar / 2
    draw.line((x - half, y - half, x + half, y + half), fill=ink, width=line)
    draw.line((x - half, y + half, x + half, y - half), fill=ink, width=line)
    if resizable:
        x -= step
        draw.rounded_rectangle((x - half, y - half, x + half, y + half), bar * 0.04, outline=ink, width=line)
        x -= step
        draw.line((x - half, y, x + half, y), fill=ink, width=line)


def ease(value):
    value = min(1, max(0, value))
    return value * value * (3 - 2 * value)


class Layout:
    """一章共用的底圖：左側章節欄。"""

    def __init__(self, chapter, demo_data, edition):
        self.chapter = chapter
        self.demo_data = demo_data
        self.edition = edition
        self.icon = Image.open(ROOT / "src/EzAccounting.Desktop/Assets/AppIcon.png").convert("RGBA")

    @lru_cache(maxsize=64)
    def base(self, section):
        image = Image.new("RGB", (W, H), STAGE)
        draw = ImageDraw.Draw(image)
        for y in range(H):
            mix = y / H
            draw.line([(0, y), (SIDE, y)], fill=tuple(round(a + (b - a) * mix) for a, b in zip(TEAL, TEAL_DARK)))
        icon = self.icon.resize((72, 72), Image.LANCZOS)
        image.paste(icon, (32, 36), icon)
        draw.text((118, 42), "EzAccounting", font=font(28, "Semibold"), fill="white")
        draw.text((118, 78), f"{self.edition}操作教學", font=font(20), fill=(190, 220, 216))
        draw.line([(32, 142), (SIDE - 32, 142)], fill=(70, 130, 126), width=1)
        draw.text((32, 166), f"第 {self.chapter['number']} 章", font=font(22), fill=(190, 220, 216))
        y = 198
        for line in wrap(self.chapter["title"], font(34, "Semibold"), SIDE - 64):
            draw.text((32, y), line, font=font(34, "Semibold"), fill="white")
            y += 46
        y += 28
        for index, name in enumerate(self.chapter["sections"], 1):
            active, done = index == section, index < section
            lines = wrap(name, font(22, "Semibold"), SIDE - 118)
            if active:
                rounded(draw, (20, y - 12, SIDE - 20, y + 32 * len(lines) + 10), 12, fill=(255, 255, 255))
            mark = ORANGE if active else (130, 185, 180) if done else (70, 130, 126)
            draw.ellipse((36, y + 1, 64, y + 29), fill=mark)
            label = str(index)
            draw.text((50, y + 15), label, font=font(17, "Semibold"), fill="white", anchor="mm")
            for line in lines:
                draw.text((80, y), line, font=font(22, "Semibold" if active else "Regular"), fill=TEAL_DARK if active else (214, 232, 229))
                y += 32
            y += 26
        if self.demo_data:
            rounded(draw, (24, H - 118, SIDE - 24, H - 40), 12, outline=ORANGE, width=2)
            draw.text((SIDE / 2, H - 94), "畫面都是示範資料", font=font(20), fill="white", anchor="mm")
            draw.text((SIDE / 2, H - 64), "請勿拿去申報或上傳", font=font(20, "Semibold"), fill=(255, 190, 120), anchor="mm")
        return image


def stage_center():
    return SIDE + (W - SIDE) / 2


def draw_caption(image, text):
    face = font(38, "Medium")
    width = face.getlength(text)
    x, y = stage_center(), 1018
    layer = Image.new("RGBA", image.size)
    draw = ImageDraw.Draw(layer)
    rounded(draw, (x - width / 2 - 30, y - 34, x + width / 2 + 30, y + 34), 14, fill=(12, 28, 28, 225))
    draw.text((x, y), text, font=face, fill="white", anchor="mm")
    image.paste(layer, (0, 0), layer)


def draw_card(image, card, title=None):
    draw = ImageDraw.Draw(image)
    left, right = SIDE + 90, W - 90
    if title:                               # 章節開頭
        x = stage_center()
        draw.text((x, 330), f"第 {title['number']} 章", font=font(44, "Medium"), fill=TEAL, anchor="mm")
        draw.text((x, 430), title["title"], font=font(84, "Semibold"), fill=INK, anchor="mm")
        draw.line([(x - 70, 510), (x + 70, 510)], fill=ORANGE, width=6)
        for index, name in enumerate(title["sections"]):
            draw.text((x, 580 + index * 52), name, font=font(32), fill=MUTED, anchor="mm")
        return
    rows = sum(len(wrap(line, font(36), right - left - 44)) for line in card["lines"])
    height = 130 + (90 if card.get("notice") else 0) + (200 if card.get("flow") else 0) + rows * 54 + len(card["lines"]) * 20
    top = max(60, 470 - height / 2)
    draw.text((left, top), card["heading"], font=font(56, "Semibold"), fill=INK)
    draw.line([(left, top + 86), (left + 96, top + 86)], fill=ORANGE, width=6)
    y = top + 130
    if card.get("notice"):
        face = font(28, "Medium")
        width = face.getlength(card["notice"])
        rounded(draw, (left, y, left + width + 48, y + 54), 27, fill=(255, 236, 214), outline=ORANGE, width=2)
        draw.text((left + 24, y + 27), card["notice"], font=face, fill=(150, 78, 8), anchor="lm")
        y += 90
    if card.get("flow"):
        nodes = card["flow"]
        gap, active = 44, card.get("active")
        width = (right - left - gap * (len(nodes) - 1)) / len(nodes)
        for index, name in enumerate(nodes):
            x = left + index * (width + gap)
            on = active is None or index == active
            rounded(draw, (x, y, x + width, y + 150), 18, fill=TEAL if on else (255, 255, 255), outline=TEAL, width=3)
            lines = wrap(name, font(28, "Semibold"), width - 28)
            for row, line in enumerate(lines):
                draw.text((x + width / 2, y + 75 + (row - (len(lines) - 1) / 2) * 38), line, font=font(28, "Semibold"), fill="white" if on else TEAL, anchor="mm")
            if index:
                ax = x - gap / 2
                draw.polygon([(ax - 9, y + 62), (ax + 11, y + 75), (ax - 9, y + 88)], fill=ORANGE)
        y += 200
    for line in card["lines"]:
        rounded(draw, (left, y + 16, left + 12, y + 28), 3, fill=ORANGE)
        for row in wrap(line, font(36), right - left - 44):
            draw.text((left + 40, y), row, font=font(36), fill=INK)
            y += 54
        y += 20


def draw_dialog(image, event, windows=False):
    layer = Image.new("RGBA", image.size)
    draw = ImageDraw.Draw(layer)
    width, height = 760, 190 + 58 * len(event["items"])
    x, y = stage_center() - width / 2, 470 - height / 2
    draw.rectangle((SIDE, 0, W, H), fill=(10, 30, 30, 90))
    rounded(draw, (x, y, x + width, y + height), 12 if windows else 18, fill=(255, 255, 255, 255))
    draw.text((x + 32, y + 24), event["title"], font=font(28, "Semibold"), fill=INK)
    draw.text((x + width - 32, y + 40), "系統的檔案視窗（示意）", font=font(18), fill=MUTED, anchor="rm")
    row = y + 78
    for item in event["items"]:
        chosen = item == event["selected"]
        rounded(draw, (x + 24, row, x + width - 24, row + 50), 8, fill=(10, 110, 215, 255) if chosen else (255, 255, 255, 255))
        draw.text((x + 48, row + 25), item, font=font(24, "Medium" if chosen else "Regular"), fill="white" if chosen else INK, anchor="lm")
        row += 58
    label = event["button"]
    size = font(24, "Medium").getlength(label) + 56
    right = x + width - 32 - (110 if windows else 0)
    if windows:                             # Windows 的確定按鈕在「取消」的左邊
        rounded(draw, (right + 12, y + height - 74, right + 110, y + height - 24), 8, fill=(251, 251, 251, 255), outline=(200, 204, 204, 255), width=2)
        draw.text((right + 61, y + height - 49), "取消", font=font(24), fill=INK, anchor="mm")
    rounded(draw, (right - size, y + height - 74, right, y + height - 24), 10, fill=(10, 110, 215, 255), outline=(*ORANGE, 255), width=4)
    draw.text((right - size / 2, y + height - 49), label, font=font(24, "Medium"), fill="white", anchor="mm")
    image.paste(layer, (0, 0), layer)


# ---------- 合成 ----------

class Composer:
    def __init__(self, directory, args, cache):
        self.directory = directory
        self.chapter = json.loads((directory / "timeline.json").read_text("utf-8"))
        self.layout = Layout(self.chapter, self.chapter.get("demoData", True), args.edition)
        # mac 與 windows 是程式自己的視窗；desktop 是裁切過的 Windows 桌面，視窗外框已經在畫面裡
        self.platform = self.chapter.get("platform") or "mac"
        self.args, self.cache = args, cache
        self.frame = self.view = self.zoom = None
        self.cursor = None
        self.frames = {event["file"]: event for step in self.chapter["steps"] for event in step["events"] if event["kind"] == "frame"}

    @lru_cache(maxsize=6)
    def picture(self, name):
        """錄下的畫面；彈窗疊在主視窗上。"""
        image = Image.open(self.directory / name).convert("RGB")
        event = self.frames[name]
        if "backdrop" not in event:
            return image
        back = Image.open(self.directory / event["backdrop"]).convert("RGB")
        back = Image.blend(back, Image.new("RGB", back.size, (0, 0, 0)), 0.28)
        ratio = back.width / event["width"]
        x, y, w, h = (round(value * ratio) for value in event["rect"])
        bar = round(28 * ratio)
        panel = Image.new("RGB", (w, h + bar), (236, 238, 238))
        panel.paste(image, (0, bar))
        draw = ImageDraw.Draw(panel)
        if self.platform == "windows":
            windows_title_bar(panel, w, bar, event["title"], resizable=False)
        else:
            draw.ellipse((bar * 0.55, bar * 0.28, bar * 0.99, bar * 0.72), fill=(255, 95, 87))
            draw.text((w / 2, bar / 2), event["title"], font=font(round(13 * ratio), "Medium"), fill=(70, 80, 80), anchor="mm")
        mask = Image.new("L", panel.size)
        ImageDraw.Draw(mask).rounded_rectangle((0, 0, w - 1, h + bar - 1), 20, fill=255)
        back.paste(panel, (x, y - bar), mask)
        return back

    def schedule(self):
        """依旁白長度排出每一步的起訖時間。"""
        intro = {"section": 0, "caption": f"第 {self.chapter['number']} 章，{self.chapter['title']}。", "events": [], "length": 0, "title": self.chapter}
        steps = [intro] + self.chapter["steps"]
        with ThreadPoolExecutor(6) as pool:
            audio = list(pool.map(lambda step: narrate(spoken(step["caption"]), self.args, self.cache), steps))
        start = 0.0
        for step, samples in zip(steps, audio):
            voice = len(samples) / RATE
            step["audio"], step["voice"], step["start"] = samples, voice, start
            if step.get("anchors"):         # 等旁白講到指定的地方，才繼續後面的動作
                self.align(step)
            step["offset"] = 0.15 if step.get("anchors") else min(2.2, max(0.15, (voice + 0.25 - step["length"]) * 0.4))
            step["duration"] = round(max(voice + 0.75, step["offset"] + step["length"] + 0.5) * FPS) / FPS + (0.8 if "title" in step else 0)
            start += step["duration"]
        steps[-1]["duration"] += 0.8
        return steps

    @staticmethod
    def align(step):
        shift, begin = 0.0, 0
        for anchor in [*step["anchors"], {"event": len(step["events"]), "time": step["length"], "part": 0}]:
            for event in step["events"][begin: anchor["event"]]:
                event["at"] += shift
            begin = anchor["event"]
            shift += max(0.0, step["voice"] * anchor["part"] - 0.05 - anchor["time"] - shift)
        step["length"] += shift

    def title(self):
        """視窗標題；彈窗的標題另外畫，這裡是後面的主視窗。"""
        return self.frame.get("window", "EzAccounting")

    def geometry(self):
        width, height = self.frame["width"], self.frame["height"]
        title_bar = TITLE_BAR if self.title() else 0        # 沒有標題時只顯示畫面
        scale = min(1440 / width, 900 / (height + title_bar))
        w, h, bar = width * scale, height * scale, title_bar * scale
        x, y = stage_center() - w / 2, 34 + (900 - h - bar) / 2
        return scale, round(x), round(y + bar), round(w), round(h), round(bar)

    def to_stage(self, x, y):
        _, left, top, w, h, _ = self.geometry()
        vx, vy, vw, vh = self.view
        return left + (x - vx) / vw * w, top + (y - vy) / vh * h

    @staticmethod
    def zoom_view(rect, size):
        """把要看的範圍放大到畫面中間，最多 1.5 倍，並保持原來的長寬比例。"""
        fw, fh = size
        x, y, w, h = rect
        ratio = min(1.5, fw / (w + 60), fh / (h + 60))
        if ratio <= 1.08:
            return (0, 0, fw, fh)
        vw, vh = fw / ratio, fh / ratio
        return (min(max(0, x + w / 2 - vw / 2), fw - vw), min(max(0, y + h / 2 - vh / 2), fh - vh), vw, vh)

    def changed(self, before, after):
        """兩張畫面不同的範圍，用視窗座標表示。"""
        width, height = self.frame_size
        small = [np.asarray(self.picture(name).resize((round(width / 4), round(height / 4)), Image.BOX), np.int16) for name in (before, after)]
        if small[0].shape != small[1].shape:
            return None
        rows, columns = np.nonzero(np.abs(small[0] - small[1]).max(axis=2) > 10)
        return None if len(rows) == 0 else (columns.min() * 4, rows.min() * 4, columns.max() * 4 + 4, rows.max() * 4 + 4)

    def plan_camera(self, steps):
        """每一步放大到操作與變動的範圍；目前的鏡頭看得到就不動，避免畫面一直晃。"""
        previous, shot, view = None, None, None
        for step in steps:
            if step.get("card") or "title" in step:
                continue
            segments = []                       # 同一種取景算一段，換取景時直接切換
            for event in step["events"]:
                kind = event["kind"]
                if kind == "frame":
                    if not segments or self.shot_of(event) != self.shot_of(segments[-1][0]):
                        segments.append((event, []))
                    self.frame_size = (event["width"], event["height"])
                    if previous and previous != event["file"] and self.shot_of(event) == shot:
                        if (box := self.changed(previous, event["file"])) is not None:
                            segments[-1][1].append(box)
                    previous, shot = event["file"], self.shot_of(event)
                elif kind == "highlight":
                    x, y, w, h = event["rect"]
                    segments[-1][1].append((x, y, x + w, y + h))
                elif kind == "click":
                    segments[-1][1].append((event["x"] - 30, event["y"] - 20, event["x"] + 30, event["y"] + 20))
            for first, boxes in segments:
                size = (first["width"], first["height"])
                current = view[1] if view and view[0] == self.shot_of(first) else None
                target = current or (0, 0, *size)
                if boxes:
                    x0, y0 = min(box[0] for box in boxes), min(box[1] for box in boxes)
                    x1, y1 = max(box[2] for box in boxes), max(box[3] for box in boxes)
                    target = self.zoom_view((x0, y0, x1 - x0, y1 - y0), size)
                    if current:
                        vx, vy, vw, vh = current
                        if vx <= max(0, x0 - 10) and vy <= max(0, y0 - 10) and vx + vw >= min(size[0], x1 + 10) and vy + vh >= min(size[1], y1 + 10) and vw < target[2] * 1.3:
                            target = current
                view = (self.shot_of(first), target)
                first["view"] = target

    @staticmethod
    def shot_of(event):
        return event.get("shot") or (event["width"], event["height"])

    @lru_cache(maxsize=8)
    def window(self, section, name, view, size, title):
        image = self.layout.base(section).copy()
        _, left, top, w, h, bar = size
        shadow = Image.new("L", (w + 120, h + bar + 120))
        ImageDraw.Draw(shadow).rounded_rectangle((60, 60, w + 60, h + bar + 60), 16, fill=90)
        image.paste((20, 50, 50), (left - 60, top - bar - 48), shadow.filter(ImageFilter.GaussianBlur(22)))
        picture = self.picture(name)
        ratio = picture.width / self.frame["width"]
        content = picture.resize((w, h), Image.LANCZOS, box=(
            max(0, view[0] * ratio), max(0, view[1] * ratio), min(picture.width, (view[0] + view[2]) * ratio), min(picture.height, (view[1] + view[3]) * ratio)))
        panel = Image.new("RGB", (w, h + bar), (236, 238, 238))
        draw = ImageDraw.Draw(panel)
        if not bar:
            pass
        elif self.platform == "windows":
            windows_title_bar(panel, w, bar, title)
        elif self.platform == "mac":
            for index, colour in enumerate(((255, 95, 87), (254, 188, 46), (40, 200, 64))):
                draw.ellipse((16 + index * 24, bar / 2 - 7, 30 + index * 24, bar / 2 + 7), fill=colour)
            draw.text((w / 2, bar / 2), title, font=font(18, "Medium"), fill=(70, 80, 80), anchor="mm")
        else:
            draw.text((18, bar / 2), title, font=font(18, "Medium"), fill=(70, 80, 80), anchor="lm")
        panel.paste(content, (0, bar))
        mask = Image.new("L", panel.size)
        ImageDraw.Draw(mask).rounded_rectangle((0, 0, w - 1, h + bar - 1), 14, fill=255)
        image.paste(panel, (left, top - bar), mask)
        return image

    def render(self, steps, sink):
        last_key = last = None
        for step in steps:
            events = [dict(event, at=event["at"] + step["offset"]) for event in step["events"]]
            for event in events:            # 第一張畫面一開始就要出現
                if event["kind"] == "frame":
                    event["at"] = 0
                    break
            texts = cues(step["caption"])
            weights = np.cumsum([0] + [len(text) + 2 for text in texts]) / sum(len(text) + 2 for text in texts)
            step["cues"] = [(step["start"] + 0.2 + step["voice"] * a, step["start"] + 0.2 + step["voice"] * b + (0.35 if index == len(texts) - 1 else 0), text)
                            for index, (a, b, text) in enumerate(zip(weights, weights[1:], texts))]
            position, highlight, click, dialog, motion, camera = 0, None, None, None, None, None
            for index in range(round(step["duration"] * FPS)):
                t = index / FPS
                while position < len(events) and events[position]["at"] <= t + 1e-6:
                    event = events[position]
                    position += 1
                    kind = event["kind"]
                    if kind == "frame":
                        if self.frame is None or self.shot_of(self.frame) != self.shot_of(event):
                            self.view, camera = event.get("view") or (0, 0, event["width"], event["height"]), None
                            self.cursor = self.cursor or (event["width"] / 2, event["height"] / 2)
                        elif event.get("view") and tuple(event["view"]) != tuple(self.view):
                            camera = (self.view, event["view"], t)
                        self.frame = event
                        if "cursor" in event:       # 取景不同時，游標換算成新的座標
                            self.cursor, motion = tuple(event["cursor"]), None
                    elif kind == "highlight":
                        highlight = (event["rect"], event["at"], None)
                    elif kind == "move":
                        motion = (self.cursor, (event["x"], event["y"]), event["at"], event["seconds"])
                    elif kind == "click":
                        click = event["at"]
                        if highlight:
                            highlight = (highlight[0], highlight[1], event["at"] + 0.12)
                    elif kind == "dialog":
                        dialog = event
                    elif kind == "dialogEnd":
                        dialog = None
                if motion:
                    begin, end, at, seconds = motion
                    mix = ease((t - at) / seconds)
                    self.cursor = tuple(a + (b - a) * mix for a, b in zip(begin, end))
                if camera:
                    mix = ease((t - camera[2]) / 0.8)
                    self.view = tuple(a + (b - a) * mix for a, b in zip(camera[0], camera[1]))
                if highlight and highlight[2] is not None and t > highlight[2]:
                    highlight = None
                ripple = (t - click) / 0.45 if click is not None and t - click < 0.45 else None
                moment = step["start"] + t
                caption = next((text for a, b, text in step["cues"] if a <= moment < b), None)
                glow = round(ease((t - highlight[1]) / 0.25), 2) if highlight else 0
                overlay = "title" in step or step.get("card") is not None
                key = (step["start"] if overlay else self.frame["file"], self.view, self.cursor, highlight and tuple(highlight[0]), glow, ripple, caption, dialog and dialog["at"], step["section"])
                if key != last_key:
                    last, last_key = self.draw(step, overlay, highlight, glow, ripple, caption, dialog), key
                sink(last)

    def draw(self, step, overlay, highlight, glow, ripple, caption, dialog):
        if overlay:
            image = self.layout.base(step["section"]).copy()
            draw_card(image, step.get("card"), step.get("title"))
        else:
            image = self.window(step["section"], self.frame["file"], tuple(self.view), self.geometry(), self.title()).copy()
            draw = ImageDraw.Draw(image, "RGBA")
            _, left, top, w, h, _ = self.geometry()
            if highlight:
                x, y, rw, rh = highlight[0]
                (x0, y0), (x1, y1) = self.to_stage(x, y), self.to_stage(x + rw, y + rh)
                box = (max(left, x0 - 6), max(top, y0 - 6), min(left + w, x1 + 6), min(top + h, y1 + 6))
                if box[2] > box[0] and box[3] > box[1]:
                    rounded(draw, box, 10, outline=(*ORANGE, round(255 * glow)), width=5)
            if not dialog:
                x, y = self.to_stage(*self.cursor)
                if ripple is not None:
                    radius = 10 + 34 * ripple
                    draw.ellipse((x - radius, y - radius, x + radius, y + radius), outline=(*ORANGE, round(255 * (1 - ripple))), width=6)
                if left <= x <= left + w and top <= y <= top + h:
                    pointer = cursor_image(self.platform != "mac")
                    image.paste(pointer, (round(x) - 4, round(y) - 3), pointer)
            else:
                draw_dialog(image, dialog, self.platform == "windows")
        if caption:
            draw_caption(image, caption)
        return image.tobytes()

    def run(self, output):
        name = f"{self.chapter['number']:02d}-{self.chapter['title']}"
        steps = self.schedule()
        total = steps[-1]["start"] + steps[-1]["duration"]
        track = np.zeros(math.ceil(total * RATE) + RATE, np.float32)
        for step in steps:
            begin = round((step["start"] + 0.2) * RATE)
            track[begin: begin + len(step["audio"])] += step["audio"]
        sound = self.cache / f"{name}.wav"
        with wave.open(str(sound), "wb") as file:
            file.setnchannels(1), file.setsampwidth(2), file.setframerate(RATE)
            file.writeframes((np.clip(track[: round(total * RATE)], -1, 1) * 32767).astype("<i2").tobytes())
        video = output / f"{name}.mp4"
        encoder = subprocess.Popen(
            ["ffmpeg", "-v", "error", "-y", "-f", "rawvideo", "-pix_fmt", "rgb24", "-s", f"{W}x{H}", "-r", str(FPS), "-i", "-", "-i", str(sound),
             "-c:v", "libx264", "-preset", "medium", "-crf", "19", "-pix_fmt", "yuv420p", "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709",
             "-vf", "scale=out_color_matrix=bt709", "-af", "loudnorm=I=-16:TP=-1.5:LRA=11", "-c:a", "aac", "-b:a", "160k", "-ar", str(RATE), "-movflags", "+faststart", str(video)],
            stdin=subprocess.PIPE)
        self.plan_camera(steps)
        self.render(steps, encoder.stdin.write)
        encoder.stdin.close()
        if encoder.wait():
            sys.exit(f"{name} 合成失敗")
        entries = [cue for step in steps for cue in step["cues"]]
        write_subtitles(output / f"{name}.srt", entries)
        print(f"{name}：{total:.1f} 秒，{len(steps)} 步", flush=True)


    def stills(self, output):
        """每個有標示的動作存一張截圖：沒有字幕與游標，保留錄製時的解析度。"""
        count = 0
        for number, step in enumerate(self.chapter["steps"], 1):
            name = part = None
            marks = [event for event in step["events"] if event["kind"] in ("frame", "highlight")]
            for index, event in enumerate(marks):
                if event["kind"] == "frame":
                    name = event["file"]
                    if index + 1 < len(marks):
                        continue
                image = self.picture(name).copy()
                if event["kind"] == "highlight":
                    ratio = image.width / self.frames[name]["width"]
                    x, y, w, h = (value * ratio for value in event["rect"])
                    box = (max(2, x - 8), max(2, y - 8), min(image.width - 3, x + w + 8), min(image.height - 3, y + h + 8))
                    if box[2] > box[0] and box[3] > box[1]:
                        rounded(ImageDraw.Draw(image), box, 12, outline=ORANGE, width=round(3 * ratio))
                part = (part or 0) + 1
                image.save(output / f"{self.chapter['number']:02d}-{number:02d}-{part}.png", optimize=True)
                count += 1
        print(f"第 {self.chapter['number']} 章：{count} 張截圖", flush=True)


def join(output, edition):
    """把各章接成完整版，字幕的時間一起往後移，並加上章節標記。"""
    videos = sorted(output.glob("0?-*.mp4"))
    listing, marks = output / ".cache" / "join.txt", output / ".cache" / "chapters.txt"
    listing.write_text("".join(f"file '{path.resolve()}'\n" for path in videos), "utf-8")
    start, entries, metadata = 0.0, [], [";FFMETADATA1\n"]
    for path in videos:
        probe = subprocess.run(["ffprobe", "-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", str(path)], capture_output=True, text=True, check=True)
        length = float(probe.stdout)
        for begin, end, text in re.findall(r"(\S+) --> (\S+)\n(.+)\n", path.with_suffix(".srt").read_text("utf-8")):
            entries.append((start + seconds_of(begin), start + seconds_of(end), text))
        metadata.append(f"[CHAPTER]\nTIMEBASE=1/1000\nSTART={round(start * 1000)}\nEND={round((start + length) * 1000)}\ntitle={path.stem}\n")
        print(stamp(start)[:8], path.stem)
        start += length
    marks.write_text("".join(metadata), "utf-8")
    full = output / f"EzAccounting {edition}操作教學（完整版）.mp4"
    subprocess.run(["ffmpeg", "-v", "error", "-y", "-f", "concat", "-safe", "0", "-i", str(listing), "-i", str(marks), "-map", "0", "-map_metadata", "1", "-map_chapters", "1",
                    "-c", "copy", "-movflags", "+faststart", str(full)], check=True)
    write_subtitles(full.with_suffix(".srt"), entries)
    print(f"完整版 {stamp(start)[:8]}")


def write_subtitles(path, entries):
    path.write_text("".join(f"{i}\n{stamp(a)} --> {stamp(b)}\n{text}\n\n" for i, (a, b, text) in enumerate(entries, 1)), "utf-8")


def seconds_of(text):
    hours, minutes, seconds = text.replace(",", ".").split(":")
    return int(hours) * 3600 + int(minutes) * 60 + float(seconds)


def stamp(seconds):
    millis = round(seconds * 1000)
    return f"{millis // 3600000:02d}:{millis // 60000 % 60:02d}:{millis // 1000 % 60:02d},{millis % 1000:03d}"


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("recording", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--chapters", help="只合成這些章，例如 2,3")
    parser.add_argument("--voice", default="Meijia (Premium)", help="macOS 語音")
    parser.add_argument("--rate", type=int, default=185, help="macOS 語音每分鐘的字數")
    parser.add_argument("--voice-dir", type=Path, help="改用這個資料夾裡的錄音")
    parser.add_argument("--list-lines", action="store_true", help="列出每句旁白的代碼與讀法")
    parser.add_argument("--stills", action="store_true", help="輸出操作手冊用的截圖，不合成影片")
    parser.add_argument("--edition", default="", help="版本名稱，例如「Windows 版」；Mac 版留空")
    parser.add_argument("--join", action="store_true", help="把輸出資料夾裡的各章接成完整版")
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    cache = args.output / ".cache"
    cache.mkdir(exist_ok=True)
    if args.join:
        return join(args.output, args.edition)
    wanted = {int(value) for value in args.chapters.split(",")} if args.chapters else None
    for directory in sorted(args.recording.glob("chapter*")):
        if wanted is None or int(directory.name[-2:]) in wanted:
            composer = Composer(directory, args, cache)
            if args.list_lines:
                title = f"第 {composer.chapter['number']} 章，{composer.chapter['title']}。"
                for caption in [title, *(step["caption"] for step in composer.chapter["steps"])]:
                    print(line_key(spoken(caption)), spoken(caption), sep="\t")
            elif args.stills:
                composer.stills(args.output)
            else:
                composer.run(args.output)


if __name__ == "__main__":
    main()
