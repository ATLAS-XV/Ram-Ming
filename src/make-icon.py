"""Draws app.ico: a RAM stick, tilted like something about to hit. (needs PySide6)
  make-icon.py app.ico                     the icon
  make-icon.py assets <folder>             tiles for the Store package
  make-icon.py store <folder> <logo.png>   pictures for the Store page
  make-icon.py button <file.png>           the download button of the project page"""
import os
import struct
import sys
from PySide6.QtCore import QBuffer, QByteArray, QIODevice, QPointF, QRectF, Qt
from PySide6.QtGui import QColor, QFont, QGuiApplication, QImage, QPainter, QPolygonF


def poly(p, color, *xy):
    p.setBrush(QColor(color))
    p.drawPolygon(QPolygonF([QPointF(xy[i], xy[i + 1]) for i in range(0, len(xy), 2)]))


def draw(size):
    big = size * 8
    im = QImage(big, big, QImage.Format.Format_ARGB32_Premultiplied)
    im.fill(0)
    p = QPainter(im)
    p.setRenderHint(QPainter.RenderHint.Antialiasing)
    p.setPen(Qt.PenStyle.NoPen)
    p.scale(big / 32, big / 32)
    p.translate(16, 16)
    p.rotate(-45)
    small = size < 32
    L, H = 16.2, 7.2  # half length, half height on a 32 grid
    pins = 4.0 if small else 3.4
    # board with cut corners, and the gap in the pins that every RAM stick has
    poly(p, "#FF5A26", -L, -H + 2.6, -L + 2.6, -H, L - 2.6, -H, L, -H + 2.6, L, H - pins, -L, H - pins)
    if not small:
        poly(p, "#FF9468", -L, -H + 2.6, -L + 2.6, -H, L - 2.6, -H, L, -H + 2.6, L - .4, -H + 2.9, L - 2.9, -H + .8, -L + 2.9, -H + .8, -L + .4, -H + 2.9)
    x0, x1, gap = -L + 1.4, L - 1.4, 3.2
    if small:
        for a, b in ((x0, gap - 1.6), (gap + 1.6, x1)):
            p.fillRect(QRectF(a, H - pins, b - a, pins), QColor("#FFD08A"))
    else:
        step = 2.0 if size < 64 else 1.55
        x = x0
        while x + step * .62 <= x1 + .01:
            if abs(x + step * .31 - gap) > 1.5:
                p.fillRect(QRectF(x, H - pins, step * .62, pins), QColor("#FFD08A"))
            x += step
    n = 3 if small else 4
    room, space = 2 * L - 4.4, 1.9 if small else 1.7
    w = (room - space * (n - 1)) / n
    for i in range(n):
        r = QRectF(-L + 2.2 + i * (w + space), -H + 2.4, w, 2 * H - pins - 4.4)
        p.fillRect(r, QColor("#170C08"))
        if size >= 48:
            p.fillRect(QRectF(r.x() + .8, r.y() + .8, r.width() * .45, .55), QColor("#7A4A38"))
    p.end()
    return im.scaled(size, size, Qt.AspectRatioMode.IgnoreAspectRatio, Qt.TransformationMode.SmoothTransformation)


def on_canvas(w, h, share, back=None):
    """The icon in the middle of a w by h picture, taking up the given share of its height."""
    im = QImage(w, h, QImage.Format.Format_ARGB32_Premultiplied)
    im.fill(QColor(back) if back else 0)
    s = round(min(w, h) * share)
    p = QPainter(im)
    p.drawImage((w - s) // 2, (h - s) // 2, draw(s))
    p.end()
    return im


def save(im, path):
    if not im.save(path, "PNG"):
        sys.exit("could not write " + path)


def ico(path):
    frames = []
    for s in (16, 20, 24, 32, 40, 48, 64, 256):
        data = QByteArray()
        b = QBuffer(data)
        b.open(QIODevice.OpenModeFlag.WriteOnly)
        draw(s).save(b, "PNG")
        frames.append((s, bytes(data)))
    at = 6 + 16 * len(frames)
    out = struct.pack("<HHH", 0, 1, len(frames))
    for s, d in frames:
        out += struct.pack("<BBBBHHII", s % 256, s % 256, 0, 0, 1, 32, len(d), at)
        at += len(d)
    with open(path, "wb") as f:
        f.write(out + b"".join(d for _, d in frames))


def assets(folder):
    os.makedirs(folder, exist_ok=True)
    for name, w, h, share in (("Square44x44Logo", 44, 44, .92), ("Square150x150Logo", 150, 150, .56), ("Wide310x150Logo", 310, 150, .56), ("StoreLogo", 50, 50, .92)):
        for scale in (100, 125, 150, 200, 400):
            save(on_canvas(round(w * scale / 100), round(h * scale / 100), share), f"{folder}/{name}.scale-{scale}.png")
        save(on_canvas(w, h, share), f"{folder}/{name}.png")
    for s in (16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 256):
        for form in ("", "_altform-unplated", "_altform-lightunplated"):
            save(draw(s), f"{folder}/Square44x44Logo.targetsize-{s}{form}.png")


def store(folder, logo):
    """The two pictures the Store page asks for besides screenshots."""
    os.makedirs(folder, exist_ok=True)
    save(on_canvas(300, 300, .74, "#0D1115").convertToFormat(QImage.Format.Format_RGB888), f"{folder}/icon 300x300.png")
    im = QImage(1920, 1080, QImage.Format.Format_ARGB32_Premultiplied)
    im.fill(QColor("#0D1115"))
    p = QPainter(im)
    p.setRenderHint(QPainter.RenderHint.Antialiasing)
    p.setPen(Qt.PenStyle.NoPen)
    for color, pts in (("#222B34", (0, 0, 620, 0, 380, 1080, 0, 1080)), ("#FF5A26", (640, 0, 700, 0, 460, 1080, 400, 1080)), ("#222B34", (1540, 0, 1920, 0, 1920, 1080, 1300, 1080))):
        poly(p, color, *pts)
    e = QImage(logo).scaledToHeight(940, Qt.TransformationMode.SmoothTransformation)
    p.drawImage((1920 - e.width()) // 2, 70, e)
    p.end()
    save(im.convertToFormat(QImage.Format.Format_RGB888), f"{folder}/hero 1920x1080.png")


def button(path):
    """Twice the size it is shown at, so that it stays sharp."""
    app = QGuiApplication([])  # needed for text
    w, h, cut = 640, 136, 34
    im = QImage(w, h, QImage.Format.Format_ARGB32_Premultiplied)
    im.fill(0)
    p = QPainter(im)
    p.setRenderHint(QPainter.RenderHint.Antialiasing)
    p.setPen(Qt.PenStyle.NoPen)
    poly(p, "#FF5A26", 0, 0, w - cut, 0, w, cut, w, h, cut, h, 0, h - cut)
    poly(p, "#160A05", 62, 34, 82, 34, 82, 62, 98, 62, 72, 90, 46, 62, 62, 62)  # an arrow down, onto a tray
    p.fillRect(QRectF(44, 98, 56, 8), QColor("#160A05"))
    p.setPen(QColor("#160A05"))
    f = QFont("Bahnschrift")
    f.setPixelSize(50)
    f.setWeight(QFont.Weight.Bold)
    f.setStretch(QFont.Stretch.Condensed)
    p.setFont(f)
    p.drawText(QPointF(130, 68), "DOWNLOAD RAM-MING")
    f = QFont("Segoe UI")
    f.setPixelSize(26)
    f.setWeight(QFont.Weight.DemiBold)
    p.setFont(f)
    p.drawText(QPointF(131, 107), "Installer for Windows 10 and 11, free")
    p.end()
    save(im, path)


if sys.argv[1] == "assets":
    assets(sys.argv[2])
elif sys.argv[1] == "store":
    store(sys.argv[2], sys.argv[3])
elif sys.argv[1] == "button":
    button(sys.argv[2])
else:
    ico(sys.argv[1])
