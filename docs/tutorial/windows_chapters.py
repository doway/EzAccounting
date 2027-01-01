"""把 Windows 虛擬機的擷取畫面剪成第 6、7 章，格式和其他章節相同，再交給 compose.py 合成。

用法：python3 docs/tutorial/windows_chapters.py <record-window 的輸出資料夾> <錄製資料夾> [--windows]

- 加上 --windows 是 Windows 版：EzAccounting 也在同一台電腦，不提 Mac 與搬移檔案。
- 座標以虛擬機視窗的 1456×819 為準；畫面裡只保留報稅需要的視窗，桌面與工作列換成單色。
- 檔案總管左側會列出使用者自己的資料夾，一律遮住。
- 時間是擷取時的時刻。重新錄製後，時間與座標都要重新對過。
"""
import json
import shutil
import sys
from pathlib import Path

from PIL import Image, ImageDraw

import compose

SCREEN, SCALE, TOP = 1456, 3658 / 1456, 102     # 擷取畫面 3840×2160，內容在上方黑邊以下、寬 3658
BACKDROP = (203, 216, 214)
MAIN = (417, 215, 1039.7, 568)                  # 審核程式的主畫面
EXPLORER = (431, 214.5, 1284, 696)
SIDEBAR = (432.5, 314, 605.5, 677)              # 檔案總管左側的資料夾清單


WINDOWS_EDITION = "--windows" in sys.argv


class Shot:
    """一種取景：裁切範圍，以及要保留的視窗。"""

    def __init__(self, x, y, width, height, *keep, hide=None):
        self.x, self.y, self.width, self.height, self.keep, self.hide = x, y, width, height, keep, hide


FILES = Shot(426, 211, 864, 486, EXPLORER, hide=SIDEBAR)
ICON = Shot(0, 462, 320, 180, (0, 529, 58, 596))
NOTICE = Shot(472, 256, 512, 288, (569, 304, 887, 479))
PERIOD = Shot(472, 256, 512, 288, (585, 284.8, 871, 498))
VERSION = Shot(472, 256, 512, 288, (539.5, 312, 916.5, 471))
MENU = Shot(408, 211, 640, 360, MAIN)
REVIEW = Shot(312, 174, 832, 468, MAIN, (485.5, 178.5, 971, 637.5))
SUMMARY = Shot(400, 202, 680, 382.5, MAIN, (450, 208, 1007, 577))
FORM = Shot(0, 0, 728, 409.5)
BUTTONS = Shot(0, 372, 728, 409.5)
BUTTONS_RIGHT = Shot(728, 372, 728, 409.5)
QUESTION = Shot(328, 210, 800, 450)
REPORT = Shot(440, 40, 650, 365.5)
REPORT_BAR = Shot(0, 0, 650, 365.5)
LEAVE = Shot(328, 170, 800, 450, MAIN, (338.5, 340, 1117.5, 442))


class Chapter:
    def __init__(self, raw, output, number, title, *sections):
        self.raw = sorted(path for path in raw.glob("*.png"))
        self.directory = output / f"chapter{number:02d}"
        shutil.rmtree(self.directory, ignore_errors=True)
        self.directory.mkdir(parents=True)
        self.data = {"number": number, "title": title, "sections": list(sections), "platform": "desktop", "steps": []}
        self.shot, self.last, self.cursor, self.files = None, None, (728, 400), {}

    def save(self):
        (self.directory / "timeline.json").write_text(json.dumps(self.data, ensure_ascii=False, indent=1), "utf-8")
        print(f"第 {self.data['number']} 章：{len(self.data['steps'])} 步，{len(self.files)} 張畫面")

    # ---------- 畫面 ----------

    def find(self, moment):
        """這個時刻看得到的畫面，也就是它之前最近的一張。"""
        moment = str(moment).ljust(9, "9")
        return [path for path in self.raw if path.stem <= moment][-1]

    def picture(self, path, shot):
        key = (path.stem, id(shot))
        if key in self.files:
            return self.files[key]
        image = Image.open(path).convert("RGB")
        box = lambda x0, y0, x1, y1: tuple(round(v) for v in (x0 * SCALE, TOP + y0 * SCALE, x1 * SCALE, TOP + y1 * SCALE))
        if shot.keep:
            mask = Image.new("L", image.size)
            draw = ImageDraw.Draw(mask)
            for rect in shot.keep:
                draw.rounded_rectangle(box(*rect), 20, fill=255)
            image = Image.composite(image, Image.new("RGB", image.size, BACKDROP), mask)
        if shot.hide:
            hidden = box(*shot.hide)
            draw = ImageDraw.Draw(image)
            draw.rectangle(hidden, fill=image.getpixel((hidden[0] + 4, hidden[1] + 4)))
            draw.text(((hidden[0] + hidden[2]) / 2, hidden[1] + 60), "其他資料夾已遮住", font=compose.font(26), fill=(150, 150, 150), anchor="mm")
        name = f"{len(self.files) + 1:04d}.png"
        image.crop(box(shot.x, shot.y, shot.x + shot.width, shot.y + shot.height)).save(self.directory / name)
        self.files[key] = name
        return name

    # ---------- 步驟 ----------

    def card(self, section, caption, heading, lines, notice=None, flow=None, active=None):
        card = {"heading": heading, "lines": lines, "notice": notice, "flow": flow, "active": active}
        self.data["steps"].append({"section": section, "caption": caption, "events": [], "length": 0, "card": {k: v for k, v in card.items() if v is not None}})

    def step(self, section, caption, *actions):
        self.events, self.time, self.anchors, self.caption = [], 0.0, [], caption
        if self.last:                       # 每一步都從目前的畫面開始
            self.frame(self.last, self.shot)
        for action in actions:
            action(self)
        self.data["steps"].append({"section": section, "caption": caption, "events": self.events, "anchors": self.anchors, "length": round(self.time, 3)})

    def emit(self, kind, **values):
        self.events.append({"kind": kind, "at": round(self.time, 3), **values})

    def local(self, x, y):
        return round(x - self.shot.x, 1), round(y - self.shot.y, 1)

    def frame(self, path, shot):
        self.shot, self.last = shot, path
        if self.events and self.time == 0:  # 一開始就換畫面時，不留下前一步的畫面
            self.events.clear()
        self.emit("frame", file=self.picture(path, shot), shot=f"{shot.x},{shot.y}", window="" if WINDOWS_EDITION else "Windows 11", width=shot.width, height=shot.height, cursor=self.local(*self.cursor))


def show(shot, moment):
    """直接換成這個時刻的畫面。"""
    return lambda chapter: chapter.frame(chapter.find(moment), shot)


def play(shot, begin, end, longest=0.16):
    """播放一段擷取畫面，去掉等待的時間。"""
    def run(chapter):
        first, last = (chapter.find(moment) for moment in (begin, end))
        for path in chapter.raw[chapter.raw.index(first): chapter.raw.index(last) + 1]:
            chapter.frame(path, shot)
            chapter.time += longest
    return run


def click(x, y, width, height, then=None, shot=None, double=False):
    """移到按鈕、標示、按下，再換成之後的畫面。"""
    def run(chapter):
        distance = ((x - chapter.cursor[0]) ** 2 + (y - chapter.cursor[1]) ** 2) ** 0.5
        seconds = min(0.8, 0.25 + distance / chapter.shot.width * 0.7)
        place = chapter.local(x, y)
        chapter.emit("move", x=place[0], y=place[1], seconds=round(seconds, 3))
        chapter.time += seconds
        corner = chapter.local(x - width / 2, y - height / 2)
        chapter.emit("highlight", rect=[*corner, width, height])
        chapter.time += 0.55
        chapter.cursor = (x, y)
        for _ in range(2 if double else 1):
            chapter.emit("click", x=place[0], y=place[1])
            chapter.time += 0.2
        if then:
            chapter.frame(chapter.find(then), shot or chapter.shot)
        chapter.time += 0.35
    return run


def look(x, y, width, height, seconds=1.8):
    """標示要看的範圍。"""
    def run(chapter):
        chapter.emit("highlight", rect=[*chapter.local(x, y), width, height])
        chapter.time += seconds
    return run


def when(phrase):
    """等旁白講到這幾個字，再做後面的動作。"""
    def run(chapter):
        chapter.anchors.append({"event": len(chapter.events), "time": round(chapter.time, 3), "part": chapter.caption.index(phrase) / len(chapter.caption)})
    return run


def wait(seconds):
    def run(chapter):
        chapter.time += seconds
    return run


def chapter_six(raw, output):
    sections = ("安裝官方軟體", "複製申報檔") if WINDOWS_EDITION else ("準備 Windows", "搬移申報檔")
    c = Chapter(raw, output, 6, "官方軟體準備", *sections, "開啟審核程式", "建立公司資料")
    if WINDOWS_EDITION:
        c.card(1, "申報檔產生之後，要用財政部的營業稅申報軟體審核和上傳，一樣在這台電腦上操作。", "接下來使用官方申報軟體",
               ["EzAccounting 負責記帳與產生申報檔", "審核與上傳，都由財政部的申報軟體處理"], flow=["EzAccounting\n產生申報檔", "複製到官方\n軟體的資料夾", "官方軟體\n審核並上傳"])
    else:
        c.card(1, "接下來的步驟要在 Windows 進行。可以用 Windows 電腦，也可以在 Mac 上安裝虛擬機。", "準備一台 Windows",
               ["Windows 電腦，或 Mac 上的 Windows 虛擬機", "影片使用 Parallels Desktop 與 Windows 11"], flow=["Mac\nEzAccounting", "申報檔", "Windows\n官方軟體"], active=2)
    c.card(1, "第一次使用時，先從財政部電子申報繳稅服務網，下載並安裝營業稅申報軟體。安裝位置使用預設值。", "安裝官方申報軟體",
           ["網站：tax.nat.gov.tw", r"安裝位置：C:\ETAX\BLR", "影片使用 11600.00 版，請下載當時的最新版"])
    if WINDOWS_EDITION:
        c.card(2, "接著用檔案總管，把剛才產生的申報檔，複製到官方軟體的資料夾。", "把申報檔複製到官方軟體的資料夾",
               [r"從這裡複製：產生時選擇的位置，影片是 C:\申報檔\11510", r"貼到這裡：C:\ETAX\BLR\UpLoad\Default\11510"])
    else:
        c.card(2, "把申報檔從 Mac 拿到 Windows。使用 Parallels 時，可以從 Windows 桌面的「Mac Files」找到 Mac 上的檔案。", "把檔案拿到 Windows",
               ["Parallels：開啟 Windows 桌面的「Mac Files」", "Windows 電腦：可以用隨身碟複製", "申報檔有客戶與金額資料，用完請從隨身碟刪除"])
    c.step(2, f"這是 EzAccounting 產生的資料夾{'' if WINDOWS_EDITION else '，已經拿到 Windows'}。11510 是 115 年 10 月，裡面有兩個檔案。",
           show(FILES, 190851621), when("裡面有"), look(612, 339, 520, 41, 2.2))
    c.step(2, "把兩個檔案都選取，再按上方的「複製」。",
           click(672, 350, 128, 19, 190859778), click(658, 371, 128, 19, 190901696), when("再按"), click(559, 299, 26, 24, 190904449))
    c.step(2, "接著到 C 磁碟，依序開啟 ETAX、BLR、UpLoad、Default 這四個資料夾。",
           click(720, 262, 64, 20, 190906946), when("依序"), click(648, 350, 82, 19, 190914130, double=True), click(644, 350, 82, 19, 190921523, double=True),
           click(653, 456, 90, 19, 190927794, double=True), click(652, 392, 90, 19, 190935293, double=True))
    c.step(2, "再開啟所屬年月的資料夾 11510。如果沒有這個資料夾，就自己新增一個。",
           click(650, 350, 90, 19, 190939556, double=True))
    c.step(2, "按「貼上」，兩個檔案就放好了。檔名和副檔名都不要修改。",
           click(596, 299, 26, 24, 190949545), when("檔名"), look(612, 339, 520, 41, 1.8))
    c.step(3, "回到桌面，開啟「營業稅離線審核程式」。",
           show(ICON, 190956881), when("開啟"), click(28, 562, 58, 66, double=True), show(NOTICE, 191001906))
    c.step(3, "軟體會先提醒申報期限：單月的 1 號到 15 號。網路申報到 17 號為止，18 號起就無法上傳，請提早完成。",
           look(577, 330, 304, 104, 2.4))
    c.step(3, "按「確定」，輸入申報所屬年月。按期申報要填雙數月，9–10 月就填 115 年 10 月。預設值不一定正確，記得修改。",
           click(656, 456, 138, 23, 191013359, PERIOD), when("按期"), look(746, 369, 54, 18, 1.2), when("9–10"), play(PERIOD, 191014053, 191031378))
    c.step(3, "按「確定」之後會檢查版本。每個月 20 號到 28 號不提供這項服務，顯示連線失敗是正常的，按「關閉」就好。",
           click(700, 432, 60, 27, 191035056, VERSION), when("按「關閉」"), click(814, 452, 60, 22, 191047548, MENU))
    c.step(3, "看到歡迎訊息時按「確認」，就會進入主畫面。右上角的資料所屬年月要是 11510。",
           click(821, 421, 86, 26, 191058051), when("右上角"), look(784, 238, 208, 17, 2))
    c.step(4, "第一次使用，要先建立公司資料。按「營業人基本資料建檔」。", click(765, 266, 152, 20, 191252369, FORM))
    c.step(4, "先填統一編號、公司名稱和稅籍編號，要和 EzAccounting 的公司設定相同。",
           when("統一編號"), click(175, 36, 76, 18), play(FORM, 191252868, 191255627), click(232, 59, 190, 18), play(FORM, 191301902, 191303243),
           click(175, 82, 76, 18), play(FORM, 191310441, 191312527))
    c.step(4, "接著填負責人、營業地址、聯絡人姓名和電話。",
           click(232, 105, 190, 18, 191314699), click(223, 128, 16, 16, 191315880), click(168, 226.8, 74, 13, 191330008),
           click(420, 128, 400, 18, 191333266), click(232, 149, 190, 18, 191336789), click(440, 149, 38, 18, 191340388), click(518, 149, 94, 18, 191343813))
    c.step(4, "申報種類選「按期申報」，總繳代號選「單一機構報繳」。沒有申請按月申報，也沒有分公司時，這樣選就可以。",
           click(553, 35, 16, 16, 191344842), click(433, 48, 110, 12, 191355108), when("總繳"), click(608, 58, 16, 16, 191357884), click(458, 71, 90, 12, 191400884))
    c.step(4, "自己報稅就選「自行申報」，再按「同聯絡人」帶入姓名和電話。身分證統一編號請照實填寫，示範時留白。",
           click(289, 212, 16, 16, 191403649), click(231, 226, 74, 13, 191406411), when("再按"), click(346, 214, 74, 18, 191407889), when("身分證"), look(286, 229, 196, 18, 1.8))
    c.step(4, "按下方的「新增」存檔。",
           show(BUTTONS, 191407889), click(145, 737, 286, 20, 191414531, QUESTION))
    c.step(4, "軟體會問是否採用直撥退稅。這裡先選「否」，存檔成功後按「OK」。",
           when("這裡"), click(798, 426, 134, 21, 191422293), when("按「OK」"), click(834, 417, 44, 18, 191426719, FORM), look(0, 338, 720, 15, 1.6))
    c.step(4, "下方清單出現公司資料，就完成了。按「離開」，再按「確認」，回到主畫面。",
           when("按「離開」"), show(BUTTONS_RIGHT, 191426719), click(1309, 758, 286, 20, 191432580, QUESTION), click(656, 420, 134, 20, 191437249, MENU))
    c.save()


def chapter_seven(raw, output):
    c = Chapter(raw, output, 7, "官方軟體審核", "步驟一：進銷項審核", "步驟二：核對統計表", "步驟三：申報書審核", "步驟四：勾稽審核", "審核之後")
    c.step(1, "主畫面由上而下，就是申報的順序。這一章完成前面四個步驟。",
           show(MENU, 191443299), wait(0.6), look(689, 277, 334, 85, 2.4))
    c.step(1, "先按「步驟一、進銷項資料審核」。清單會列出資料夾裡的申報檔。",
           click(764, 288, 152, 20, 191446000, REVIEW), when("清單"), look(487, 320, 422, 16, 1.6))
    c.step(1, "勾選自己的公司，再按「確定」。", click(493, 328, 14, 14, 191455317), when("再按"), click(941, 341, 46, 58, 191458024, MENU))
    c.step(1, "審核結果要看「異常件數」。成功 1 家、異常 0 家，就代表通過。", when("成功"), look(621, 367, 238, 67, 2.6))
    c.step(1, "按「確定」之後，會提醒零稅率和固定資產退稅要另外審核。沒有這兩種情況，直接按「確定」。",
           click(831, 469, 68, 20, 191515490), when("直接"), click(725, 431, 100, 23, 191527780))
    c.step(2, "步驟二是「進銷資料統計表」，用來核對金額。勾選公司，再按「執行」。",
           click(855, 309, 332, 20, 191537762, SUMMARY), when("勾選"), click(456, 289, 14, 14, 191544960), when("再按"), click(884, 558, 68, 21, 191600315, REPORT))
    c.step(2, "報表會列出這一期的合計。銷項兩張，銷售額 350,000 元，稅額 17,500 元。", when("銷項"), look(546, 241, 240, 11, 2.6))
    c.step(2, "進項三張，可以扣抵的稅額是 1,150 元。", look(546, 367.5, 240, 11, 2.2))
    c.step(2, "這些數字要和 EzAccounting 的「營業稅」頁相同。17,500 減掉 1,150，就是應繳的 16,350 元。", wait(2))
    c.step(2, "核對之後，按左上角的「Close」，回到主畫面。",
           when("按左上角"), show(REPORT_BAR, 191600315), click(248, 25, 40, 16, 191616369, MENU))
    c.step(3, "步驟三是「申報書資料審核」。同樣勾選公司，再按「確定」。",
           click(855, 330, 332, 20, 191618377, REVIEW), when("同樣"), click(493, 316, 14, 14, 191625140), when("再按"), click(941, 329, 46, 58, 191631935, MENU))
    c.step(3, "成功 1 家、異常 0 家，申報書就通過了。", look(621, 377, 238, 46, 2))
    c.step(4, "步驟四是「勾稽審核」，會比對發票明細和申報書的金額。這時會提醒檔案要放在同一個資料夾，按「OK」。",
           click(831, 458, 68, 20, 191644956), click(855, 352, 332, 20, 191649481), when("按「OK」"), click(834, 422, 48, 18, 191700529, REVIEW))
    c.step(4, "勾選公司，再按「確定」。", click(493, 316, 14, 14, 191705539), when("再按"), click(941, 329, 46, 58, 191709500, MENU))
    c.step(4, "成功 1 家、異常 0 家，四個審核步驟就全部通過了。", look(621, 377, 238, 46, 2.4))
    c.card(5, "如果出現異常，先開啟視窗上寫的記錄檔，查看原因。修改憑證後要重新產生申報檔，再從步驟一重新審核。", "審核出現異常時",
           ["記錄檔的位置，寫在審核結果的視窗裡", "不要直接修改申報檔" if WINDOWS_EDITION else "不要在 Windows 直接修改申報檔"],
           flow=["查看記錄檔", "在 EzAccounting\n修改憑證" if WINDOWS_EDITION else "回 Mac\n修改憑證", "重新產生\n申報檔",
                 "複製到官方\n軟體的資料夾" if WINDOWS_EDITION else "複製到\nWindows", "從步驟一\n重新審核"])
    c.step(5, "通過之後先不要離開。離開官方軟體會清除審核紀錄，之後要上傳，就得全部重新審核。",
           show(LEAVE, 191901912), when("離開官方"), look(350, 366, 760, 32, 2.6), when("就得"), click(799, 420, 134, 20, 191729400, MENU))
    c.step(5, "接著是「繳稅方式登錄」和「申報上傳」，在下一章說明。影片使用示範資料，所以沒有上傳。", look(689, 363, 334, 41, 2.6))
    c.save()


if __name__ == "__main__":
    source, target = Path(sys.argv[1]), Path(sys.argv[2])
    chapter_six(source, target)
    chapter_seven(source, target)
