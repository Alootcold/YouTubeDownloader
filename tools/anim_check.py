"""点击侧栏图标并连拍，验证图标动画。纯 ctypes。"""
import ctypes, sys, time
from PIL import Image

user32 = ctypes.windll.user32
gdi32 = ctypes.windll.gdi32
try:
    ctypes.windll.shcore.SetProcessDpiAwareness(2)
except Exception:
    pass

WNDENUMPROC = ctypes.WINFUNCTYPE(ctypes.c_bool, ctypes.c_void_p, ctypes.c_void_p)
found = []


def cb(h, l):
    if user32.IsWindowVisible(h):
        buf = ctypes.create_unicode_buffer(256)
        user32.GetWindowTextW(h, buf, 256)
        if "VideoKeep" in buf.value:
            found.append(h)
            return False
    return True


user32.EnumWindows(WNDENUMPROC(cb), 0)
if not found:
    print("NO_WINDOW")
    sys.exit(1)

hwnd = found[0]
user32.ShowWindow(hwnd, 3)
user32.SetForegroundWindow(hwnd)
time.sleep(1.0)

rect = ctypes.wintypes.RECT() if hasattr(ctypes, 'wintypes') else None
import ctypes.wintypes as wt
r = wt.RECT()
user32.GetWindowRect(hwnd, ctypes.byref(r))
w, h = r.right - r.left, r.bottom - r.top
print(f"window {w}x{h} at {r.left},{r.top}")


class BITMAPINFOHEADER(ctypes.Structure):
    _fields_ = [
        ("biSize", ctypes.c_uint32), ("biWidth", ctypes.c_int32),
        ("biHeight", ctypes.c_int32), ("biPlanes", ctypes.c_uint16),
        ("biBitCount", ctypes.c_uint16), ("biCompression", ctypes.c_uint32),
        ("biSizeImage", ctypes.c_uint32), ("biXPelsPerMeter", ctypes.c_int32),
        ("biYPelsPerMeter", ctypes.c_int32), ("biClrUsed", ctypes.c_uint32),
        ("biClrImportant", ctypes.c_uint32),
    ]


class BITMAPINFO(ctypes.Structure):
    _fields_ = [("bmiHeader", BITMAPINFOHEADER), ("bmiColors", ctypes.c_uint32 * 3)]


def grab(path, clip=None):
    hdc = user32.GetWindowDC(hwnd)
    memdc = gdi32.CreateCompatibleDC(hdc)
    bmp = gdi32.CreateCompatibleBitmap(hdc, w, h)
    gdi32.SelectObject(memdc, bmp)
    gdi32.BitBlt(memdc, 0, 0, w, h, hdc, 0, 0, 0x00CC0020)
    bi = BITMAPINFO()
    bi.bmiHeader.biSize = ctypes.sizeof(BITMAPINFOHEADER)
    bi.bmiHeader.biWidth = w
    bi.bmiHeader.biHeight = -h
    bi.bmiHeader.biPlanes = 1
    bi.bmiHeader.biBitCount = 32
    bi.bmiHeader.biCompression = 0
    buf = ctypes.create_string_buffer(w * h * 4)
    gdi32.GetDIBits(memdc, bmp, 0, h * h, buf, ctypes.byref(bi), 0)
    img = Image.frombuffer("RGBA", (w, h), buf, "raw", "BGRA", 0, 1)
    if clip:
        img = img.crop(clip)
    img.save(path)
    gdi32.DeleteObject(bmp)
    gdi32.DeleteDC(memdc)
    user32.ReleaseDC(hwnd, hdc)


# 目标：齿轮图标在侧栏底部。侧栏 x 约 17（窗口左边 + 17）
# 窗口坐标 -> 屏幕坐标
target_x = r.left + 17
target_y = r.top + int(sys.argv[2]) if len(sys.argv) > 2 else r.top + 565

print(f"click at screen ({target_x},{target_y})")

user32.SetCursorPos(target_x, target_y)
time.sleep(0.3)
user32.mouse_event(0x0002, 0, 0, 0, 0)  # LEFTDOWN
time.sleep(0.02)

for i in range(12):
    grab(f"/tmp/anim_{i:02d}.png")
    time.sleep(0.05)

user32.mouse_event(0x0004, 0, 0, 0, 0)  # LEFTUP
time.sleep(0.05)
for i in range(12, 20):
    grab(f"/tmp/anim_{i:02d}.png")
    time.sleep(0.05)

print("FRAMES_DONE")
