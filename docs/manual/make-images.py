"""產生操作手冊的截圖：把同一個畫面的操作位置標上編號。

用法：python3 docs/manual/make-images.py <錄製資料夾>
錄製資料夾來自教學影片（#32）的製作程式，每章有 timeline.json 與畫面。需要 Pillow。

每張圖以「步驟-順序」指定：「順序」是該步驟第幾個標示；沒有標示的畫面排在最後。
第一個是底圖，後面依序是要標示的位置；只有一個位置時不加編號。
"""
import json
import sys
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

ORANGE = (242, 140, 40)
MAX_WIDTH = 1560
FONT = "/System/Library/Fonts/Helvetica.ttc"

IMAGES = {
    "01-about": "1 7-2",
    "02-setup": "2 6-1 2-1 3-1 4-1 4-2 5-1 6-1",
    "02-home": "2 10-1 7-1 8-1 9-1 10-1",
    "02-company": "2 14-1 11-1 12-1 13-1 13-2 13-3 14-1",
    "02-accounts": "2 16-1 15-1 15-2 16-1",
    "03-list": "3 2-1 1-1 2-1",
    "03-expense": "3 8-1 3-1 3-2 4-1 5-1 6-1 7-1 8-1",
    "03-reverse": "3 11-1 10-1 11-1",
    "03-reverse-confirm": "3 11-2 11-2",
    "03-corrected": "3 13-8",
    "03-kinds": "3 15-1 14-2 15-1",
    "04-import": "4 2-2 2-1 2-2",
    "04-preview": "4 4-1 4-1",
    "04-unclassified": "4 5-1 5-1",
    "04-detail": "4 6-1 6-1",
    "04-classify": "4 8-2 7-1 8-1 8-2",
    "04-save": "4 9-1 9-1",
    "04-post": "4 10-1 10-1",
    "04-sales": "4 12-3 12-1 12-2 12-3",
    "04-reuse": "4 13-1 13-1",
    "04-post-all": "4 14-1 14-1",
    "04-post-all-confirm": "4 14-2 14-2",
    "04-paper-1": "4 17-4 16-1 17-1 17-2 17-3 17-4",
    "04-paper-2": "4 20-2 18-1 18-2 19-1 20-1 20-2",
    "04-attach": "4 21-1 21-1",
    "05-return": "5 7-1 1-1 2-1 7-1",
    "05-boxes": "5 5-1 5-1",
    "05-documents": "5 6-2 6-1 6-2",
    "05-generated": "5 7-2 7-2",
    "06-copy": "6 5-3 5-1 5-2 5-3",
    "06-open-1": "6 6-2 6-2",
    "06-open-2": "6 6-4 6-4",
    "06-open-3": "6 6-5 6-5",
    "06-folder": "6 7-1 7-1",
    "06-pasted": "6 8-2 8-1 8-2",
    "06-icon": "6 9-1 9-1",
    "06-notice": "6 11-1 10-1 11-1",
    "06-period": "6 12-1 11-2 12-1",
    "06-version": "6 12-2 12-2",
    "06-welcome": "6 13-1 13-1",
    "06-menu": "6 14-1 13-2 14-1",
    "06-company-1": "6 16-8 15-1 15-2 15-3 16-1 16-2 16-4 16-5 16-6 16-7",
    "06-company-2": "6 18-4 17-1 17-3 18-1 18-3 18-4",
    "06-add": "6 19-1 19-1",
    "06-refund": "6 20-1 20-1",
    "06-saved": "6 20-3 20-3",
    "07-steps": "7 1-1 1-1",
    "07-select": "7 3-2 3-1 3-2",
    "07-result": "7 4-1 4-1",
    "07-notice": "7 5-2 5-2",
    "07-statistics": "7 6-3 6-2 6-3",
    "07-report": "7 8-1 7-1 8-1",
    "07-close": "7 10-1 10-1",
    "07-form-select": "7 11-3 11-2 11-3",
    "07-form": "7 12-1 12-1",
    "07-match-notice": "7 13-3 13-3",
    "07-match-select": "7 14-2 14-1 14-2",
    "07-match": "7 15-1 15-1",
    "07-leave": "7 17-2 17-1 17-2",
    "08-filed": "8 5-1 4-2 5-1",
    "08-filed-confirm": "8 5-2 5-2",
    "08-payment": "8 9-3 7-3 8-1 8-2 8-3 9-1 9-2 9-3",
    "08-close": "8 12-1 10-1 12-1",
    "08-close-confirm": "8 12-2 12-2",
    "08-paid": "8 14-2 14-1 14-2",
    "08-receipt": "8 15-1 15-1",
    "09-report": "9 6-1 3-1 4-2 5-1 6-1",
    "09-ledger": "9 5-2 5-2",
    "09-backup": "9 8-1 7-1 8-1",
    "09-backup-done": "9 9-1 9-1",
    "09-password": "9 10-1 10-1",
    "09-restore": "9 11-1 11-1",
    "09-compare": "9 13-1 12-1 13-1",
}

# 只留下有內容的部分：左、上、右、下佔整張圖的比例
CROPS = {"06-icon": (0, 0.3, 0.25, 0.75), "06-add": (0, 0.78, 1, 1), "06-refund": (0, 0, 1, 0.58)}

# 欄位名稱都在左上方，編號通常放右上角；這幾張放右上角會蓋到勾選框或文字，改放左上角
LEFT = {"06-menu", "07-select", "07-statistics", "07-form-select", "07-match-select"}


def stills(step):
    """這個步驟依序出現的畫面與標示。"""
    name, found = None, []
    marks = [event for event in step["events"] if event["kind"] in ("frame", "highlight")]
    for index, event in enumerate(marks):
        if event["kind"] == "highlight":
            found.append((name, event["rect"]))
        else:
            name = event["file"]
            if index + 1 == len(marks):
                found.append((name, None))
    return found


def main(recording, output):
    chapters = {}
    for path in recording.glob("chapter*/timeline.json"):
        chapter = json.loads(path.read_text("utf-8"))
        chapters[chapter["number"]] = path.parent, chapter
    for title, spec in IMAGES.items():
        number, *refs = spec.split()
        folder, chapter = chapters[int(number)]
        found = [stills(chapter["steps"][int(step) - 1])[int(order) - 1] for step, order in (ref.split("-") for ref in refs)]
        name = found[0][0]
        image = Image.open(folder / name).convert("RGB")
        ratio = image.width / width_of(chapter, name)
        scale = min(1, MAX_WIDTH / image.width)
        image = image.resize((round(image.width * scale), round(image.height * scale)), Image.LANCZOS)
        draw(image, [[value * ratio * scale for value in rect] for _, rect in found[1:]], title in LEFT)
        if title in CROPS:
            left, top, right, bottom = CROPS[title]
            image = image.crop((round(image.width * left), round(image.height * top), round(image.width * right), round(image.height * bottom)))
        image.quantize(128, dither=Image.Dither.NONE).save(output / f"{title}.png", optimize=True)
    print(f"{len(IMAGES)} 張圖片")


def width_of(chapter, name):
    return next(event["width"] for step in chapter["steps"] for event in step["events"] if event["kind"] == "frame" and event["file"] == name)


def draw(image, rects, on_left):
    canvas = ImageDraw.Draw(image)
    font = ImageFont.truetype(FONT, 26, index=1)
    boxes = []
    for x, y, w, h in rects:
        box = max(3, x - 6), max(3, y - 6), min(image.width - 4, x + w + 6), min(image.height - 4, y + h + 6)
        canvas.rounded_rectangle(box, 9, outline=ORANGE, width=4)
        boxes.append(box)
    if len(boxes) < 2:
        return
    for number, (left, top, right, _) in enumerate(boxes, 1):
        x, y, r = max(21, left) if on_left else min(image.width - 21, right), max(21, top), 18
        canvas.ellipse((x - r, y - r, x + r, y + r), fill=ORANGE, outline="white", width=3)
        canvas.text((x, y), str(number), "white", font, anchor="mm")


if __name__ == "__main__":
    main(Path(sys.argv[1]), Path(__file__).with_name("images"))
