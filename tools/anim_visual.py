"""抓桌面侧栏区域并连拍，验证图标动画的视觉效果。"""
import ctypes, sys, time
from PIL import Image

u = ctypes.windll.user32
g = ctypes.windll.gdi32
try:
    ctypes.windll.shcore.SetProcessDpiAwareness(2)
except Exception:
    pass

CB = ctypes.WINFUNCTYPE(ctypes.c_bool, ctypes.c_void_p, ctypes.c_void_p)
found = []


def cb(h, l):
    if u.IsWindowVisible(h):
        b = ctypes.create_unicode_buffer(256)
        u.GetWindowTextW(h, b, 256)
        if "VideoKeep" in b.value:
            found.append(h)
            return False
    return True


u.EnumWindows(CB(cb), 0)
if not found:
    print("NO_WINDOW")
    sys.exit(1)

hwnd = found[0]
u.ShowWindow(hwnd, 3)
u.SetForegroundWindow(hwnd)
time.sleep(1.2)

import ctypes.wintypes as wt
r = wt.RECT()
u.GetWindowRect(hwnd, ctypes.byref(r))
SW = u.GetSystemMetrics(0)
SH = u.GetSystemMetrics(1)


class BIH(ctypes.Structure):
    _fields_ = [("biSize", ctypes.c_uint32), ("biWidth", ctypes.c_int32),
                ("biHeight", ctypes.c_int32), ("biPlanes", ctypes.c_uint16),
                ("biBitCount", ctypes.c_uint16), ("biCompression", ctypes.c_uint32),
                ("biSizeImage", ctypes.c_uint32), ("biXPelsPerMeter", ctypes.c_int32),
                ("biYPelsPerMeter", ctypes.c_int32), ("biClrUsed", ctypes.c_uint32),
                ("biClrImportant", ctypes.c_uint32)]


class BI(ctypes.Structure):
    _fields_ = [("bmiHeader", BIH), ("bmiColors", ctypes.c_uint32 * 3)]


def grab_desktop(path):
    hdc = u.GetDC(0)
    memdc = g.CreateCompatibleDC(hdc)
    bmp = g.CreateCompatibleBitmap(hdc, SW, SH)
    g.SelectObject(memdc, bmp)
    g.BitBlt(memdc, 0, 0, SW, SH, hdc, 0, 0, 0x00CC0020)
    bi = BI()
    bi.bmiHeader.biSize = ctypes.sizeof(BIH)
    bi.bmiHeader.biWidth = SW
    bi.bmiHeader.biHeight = -SH
    bi.bmiHeader.biPlanes = 1
    bi.bmiHeader.biBitCount = 32
    buf = ctypes.create_string_buffer(SW * SH * 4)
    g.GetDIBits(memdc, bmp, 0, SH * SH, buf, ctypes.byref(bi), 0)
    img = Image.frombuffer("RGBA", (SW, SH), buf, "raw", "BGRA", 0, 1)
    # 裁出侧栏
    img.crop((0, 0, 60, SH)).save(path)
    g.DeleteObject(bmp)
    g.DeleteDC(memdc)
    u.ReleaseDC(0, hdc)


target_y = int(sys.argv[1]) if len(sys.argv) > 1 else 94
sx = r.left + 22
sy = r.top + target_y
print(f"desktop {SW}x{SH}, window at {r.left},{r.top}, click ({sx},{sy})")

u.SetCursorPos(sx, sy)
time.sleep(0.4)
grab_desktop("D:/tmp/d_idle.png")

u.mouse_event(0x0002, 0, 0, 0, 0)  # down
for i in range(10):
    grab_desktop(f"D:/tmp/d_down_{i:02d}.png")
    time.sleep(0.045)
u.mouse_event(0x0004, 0, 0, 0, 0)  # up
for i in range(10, 22):
    grab_desktop(f"D:/tmp/d_up_{i:02d}.png")
    time.sleep(0.045)
print("FRAMES_DONE")
