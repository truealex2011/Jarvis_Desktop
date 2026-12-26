"""Создаёт графику для кастомного WPF-установщика Джарвиса в стиле «Графит».

Сохраняет в installer/assets:
- sidebar_bg.jpg — фон левой панели с тёплой подсветкой;
- robot.png — робот Джарвис с плавным затуханием снизу;
- eye_glow.png — точная маска свечения глаз для плавной анимации;
- orb_sheet.png — 35 настоящих кадров сферы без фона (сетка 7×5).
"""

from pathlib import Path

import numpy as np
from PIL import Image, ImageFilter

PROJECT_FOLDER = Path(__file__).resolve().parent.parent
IMAGES_FOLDER = PROJECT_FOLDER / "user_interface" / "images"
ORB_WEBP = PROJECT_FOLDER / "docs" / "readme" / "orb_live.webp"
ASSETS_FOLDER = PROJECT_FOLDER / "installer" / "assets"

SIDEBAR_SIZE = (584, 1080)
ROBOT_WIDTH = 560
ORB_CELL = 168
ORB_COLS = 7
ORB_ROWS = 5
ACCENT = (255, 138, 60)
DARK_BASE = (12, 13, 16)


def _clean_orb_frame(frame: Image.Image, size: int) -> Image.Image:
    """Убирает тёмную сетку фона, оставляя светящуюся сферу на прозрачном фоне."""
    rgb = np.asarray(frame.convert("RGB"), dtype=np.float32)
    h, w, _ = rgb.shape
    y = np.linspace(-1.0, 1.0, h)[:, None]
    x = np.linspace(-1.0, 1.0, w)[None, :]
    r = np.sqrt(x ** 2 + y ** 2)
    luma = 0.299 * rgb[..., 0] + 0.587 * rgb[..., 1] + 0.114 * rgb[..., 2]
    radial = np.clip((0.93 - r) / 0.22, 0.0, 1.0) ** 1.3
    top_fade = np.clip((y + 0.88) / 0.16, 0.0, 1.0)
    floor = np.array([22.0, 14.0, 10.0], dtype=np.float32)
    clean_rgb = np.clip((rgb - floor) * 1.18, 0.0, 255.0) * (radial * top_fade)[..., None]
    alpha = np.clip((luma - 17.0) / 36.0, 0.0, 1.0) * radial * top_fade
    rgba = np.dstack([clean_rgb, alpha * 255.0]).astype(np.uint8)
    return Image.fromarray(rgba, "RGBA").resize((size, size), Image.LANCZOS)


def build_sidebar_background(output: Path) -> None:
    """Готовит тёмный фон левой панели из настоящей текстуры темы «Графит»."""
    width, height = SIDEBAR_SIZE
    source = Image.open(IMAGES_FOLDER / "backdrops" / "graphite.webp").convert("RGB")
    scale = max(width / source.width, height / source.height)
    resized = source.resize((int(source.width * scale), int(source.height * scale)), Image.LANCZOS)
    left = (resized.width - width) // 2
    top = (resized.height - height) // 2
    arr = np.asarray(resized.crop((left, top, left + width, top + height)), dtype=np.float32)

    y = np.linspace(0.0, 1.0, height)[:, None]
    x = np.linspace(0.0, 1.0, width)[None, :]
    dark = np.array(DARK_BASE, dtype=np.float32)
    canvas = arr * 0.48 + dark * 0.52
    top_dist = np.sqrt(((x - 0.5) / 0.88) ** 2 + ((y - 0.23) / 0.30) ** 2)
    low_dist = np.sqrt(((x - 0.5) / 0.92) ** 2 + ((y - 0.72) / 0.34) ** 2)
    accent = np.array(ACCENT, dtype=np.float32)
    canvas += (np.clip(1 - top_dist, 0, 1) ** 2.1 * 0.32)[..., None] * accent
    canvas += (np.clip(1 - low_dist, 0, 1) ** 2.4 * 0.16)[..., None] * accent
    vignette = 1.0 - 0.48 * np.clip(((x - 0.5) * 1.95) ** 2 + ((y - 0.48) * 1.3) ** 2, 0.0, 1.0)
    final = np.clip(canvas * vignette[..., None], 0.0, 255.0).astype(np.uint8)
    Image.fromarray(final, "RGB").save(output, "JPEG", quality=92)


def build_robot_and_eyes(robot_out: Path, eyes_out: Path) -> None:
    """Сохраняет робота Джарвиса и точную маску свечения его глаз."""
    robot = Image.open(IMAGES_FOLDER / "agents" / "recordings.webp").convert("RGBA")
    target_h = int(robot.height * (ROBOT_WIDTH / robot.width))
    robot = robot.resize((ROBOT_WIDTH, target_h), Image.LANCZOS)

    arr = np.asarray(robot, dtype=np.float32)
    r, g, b, a = arr[..., 0], arr[..., 1], arr[..., 2], arr[..., 3]
    # Прорези глаз лежат в узкой горизонтальной полосе шлема и заметно ярче окружения.
    slits = (a > 160) & (b > 205) & (g > 195) & (b - r > 12)
    y_min, y_max = int(target_h * 0.37), int(target_h * 0.435)
    x_min, x_max = int(ROBOT_WIDTH * 0.31), int(ROBOT_WIDTH * 0.67)
    mask = np.zeros_like(slits, dtype=np.float32)
    mask[y_min:y_max, x_min:x_max] = slits[y_min:y_max, x_min:x_max].astype(np.float32)
    core = Image.fromarray((mask * 255.0).astype(np.uint8), "L")
    glow = core.filter(ImageFilter.GaussianBlur(7))
    combined = np.maximum(np.asarray(core, dtype=np.float32), np.asarray(glow, dtype=np.float32) * 1.9)
    combined = np.clip(combined, 0.0, 255.0).astype(np.uint8)
    eyes = np.zeros((target_h, ROBOT_WIDTH, 4), dtype=np.uint8)
    eyes[..., 0], eyes[..., 1], eyes[..., 2] = 195, 240, 255
    eyes[..., 3] = combined
    Image.fromarray(eyes, "RGBA").save(eyes_out, "PNG")

    fade = np.clip(np.linspace(1.65, 0.08, target_h)[:, None], 0.0, 1.0) ** 1.18
    robot.putalpha(Image.fromarray((a * fade).astype(np.uint8), "L"))
    robot.save(robot_out, "PNG")


def build_orb_sheet(output: Path) -> None:
    """Собирает спрайт-лист из 35 настоящих кадров сферы приложения."""
    source = Image.open(ORB_WEBP)
    needed = ORB_COLS * ORB_ROWS
    indices = np.linspace(0, source.n_frames - 1, needed, dtype=int)
    sheet = Image.new("RGBA", (ORB_COLS * ORB_CELL, ORB_ROWS * ORB_CELL), (0, 0, 0, 0))
    for slot, frame_index in enumerate(indices):
        source.seek(int(frame_index))
        cell = _clean_orb_frame(source, ORB_CELL)
        col = slot % ORB_COLS
        row = slot // ORB_COLS
        sheet.paste(cell, (col * ORB_CELL, row * ORB_CELL))
    sheet.save(output, "PNG", optimize=True)


def main() -> None:
    """Генерирует все графические ресурсы установщика."""
    ASSETS_FOLDER.mkdir(parents=True, exist_ok=True)
    build_sidebar_background(ASSETS_FOLDER / "sidebar_bg.jpg")
    build_robot_and_eyes(ASSETS_FOLDER / "robot.png", ASSETS_FOLDER / "eye_glow.png")
    build_orb_sheet(ASSETS_FOLDER / "orb_sheet.png")
    print(f"Готово: {ASSETS_FOLDER}")


if __name__ == "__main__":
    main()
