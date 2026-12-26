"""Собирает кастомный WPF-установщик dist/Jarvis_Setup.exe.

Использует встроенный в Windows компилятор C# (.NET Framework 4.x csc.exe),
поэтому сторонние программы вроде Inno Setup не нужны.
Внутрь установщика вшивается архив с dist/jarvis и чистым исходным кодом
(для лицензии GPL, без ключей, голосовых моделей и роликов docs/readme).
"""

import hashlib
import shutil
import struct
import subprocess
import sys
import zipfile
from pathlib import Path

PROJECT_FOLDER = Path(__file__).resolve().parent.parent
if str(PROJECT_FOLDER) not in sys.path:
    sys.path.insert(0, str(PROJECT_FOLDER))

from tools.create_installer_art import main as create_art  # noqa: E402
from tools.create_release import REQUIRED_FILES, list_files, list_source  # noqa: E402

INSTALLER_FOLDER = PROJECT_FOLDER / "installer"
ASSETS_FOLDER = INSTALLER_FOLDER / "assets"
SOURCE_CS = INSTALLER_FOLDER / "JarvisInstaller.cs"
MANIFEST = INSTALLER_FOLDER / "app.manifest"
ICON_FILE = PROJECT_FOLDER / "user_interface" / "images" / "icon.ico"
ICON_PNG = PROJECT_FOLDER / "user_interface" / "images" / "icon.png"
STUB_EXE = INSTALLER_FOLDER / "JarvisInstallerStub.exe"
PAYLOAD_ZIP = INSTALLER_FOLDER / "payload.zip"
OUTPUT_EXE = PROJECT_FOLDER / "dist" / "Jarvis_Setup.exe"
TRAILER_MAGIC = b"JRVSINST"
COPY_BLOCK = 1024 * 1024
# Ролики для README и готовые 3D-модели не нужны в копии исходного кода внутри установки.
EXCLUDED_PREFIXES = (
    ("docs", "readme"),
    ("user_interface", "models"),
)
NETFX_FOLDER = Path("C:/Windows/Microsoft.NET/Framework64/v4.0.30319")
WPF_FOLDER = NETFX_FOLDER / "WPF"


def _is_excluded(relative: Path) -> bool:
    return any(relative.parts[:len(prefix)] == prefix for prefix in EXCLUDED_PREFIXES)


def _compile_stub() -> Path:
    csc = NETFX_FOLDER / "csc.exe"
    if not csc.is_file():
        raise FileNotFoundError(f"Не найден компилятор C#: {csc}")
    command = [
        str(csc), "/nologo", "/optimize+", "/target:winexe", "/platform:x64",
        f"/out:{STUB_EXE}",
        f"/win32icon:{ICON_FILE}",
        f"/win32manifest:{MANIFEST}",
        f"/r:{WPF_FOLDER / 'PresentationFramework.dll'}",
        f"/r:{WPF_FOLDER / 'PresentationCore.dll'}",
        f"/r:{WPF_FOLDER / 'WindowsBase.dll'}",
        f"/r:{NETFX_FOLDER / 'System.Xaml.dll'}",
        f"/r:{NETFX_FOLDER / 'System.Windows.Forms.dll'}",
        f"/r:{NETFX_FOLDER / 'System.Drawing.dll'}",
        f"/r:{NETFX_FOLDER / 'System.IO.Compression.dll'}",
        f"/r:{NETFX_FOLDER / 'System.IO.Compression.FileSystem.dll'}",
        f"/resource:{ASSETS_FOLDER / 'sidebar_bg.jpg'},sidebar_bg.jpg",
        f"/resource:{ASSETS_FOLDER / 'robot.png'},robot.png",
        f"/resource:{ASSETS_FOLDER / 'eye_glow.png'},eye_glow.png",
        f"/resource:{ASSETS_FOLDER / 'orb_sheet.png'},orb_sheet.png",
        f"/resource:{ICON_PNG},icon.png",
        str(SOURCE_CS),
    ]
    subprocess.run(command, check=True)
    return STUB_EXE


def _build_payload(program: Path, target: Path) -> tuple[int, bytes]:
    digest = hashlib.sha256()
    count = 0
    with zipfile.ZipFile(target, "w", zipfile.ZIP_DEFLATED, compresslevel=6) as archive:
        for path in list_files(program):
            archive.write(path, path.relative_to(program))
            count += 1
        for path in list_source(PROJECT_FOLDER):
            relative = path.relative_to(PROJECT_FOLDER)
            if _is_excluded(relative):
                continue
            archive.write(path, Path("source") / relative)
            count += 1
    with target.open("rb") as stream:
        while chunk := stream.read(COPY_BLOCK):
            digest.update(chunk)
    return count, digest.digest()


def _append_payload(stub: Path, payload: Path, sha256_bytes: bytes, output: Path) -> None:
    offset = stub.stat().st_size
    length = payload.stat().st_size
    trailer = sha256_bytes + struct.pack("<QQQ", offset, length, 1) + TRAILER_MAGIC
    output.parent.mkdir(parents=True, exist_ok=True)
    with output.open("wb") as target:
        for part in (stub, payload):
            with part.open("rb") as source:
                shutil.copyfileobj(source, target, length=COPY_BLOCK)
        target.write(trailer)


def build_installer() -> Path:
    """Создаёт графику, компилирует WPF-оболочку и вшивает архив в Jarvis_Setup.exe."""
    program = PROJECT_FOLDER / "dist" / "jarvis"
    missing = [item for item in REQUIRED_FILES if not (program / item).is_file()]
    if missing:
        raise FileNotFoundError(f"Сначала соберите программу, не хватает: {', '.join(missing)}")

    create_art()
    try:
        stub = _compile_stub()
        print(f"Скомпилирована оболочка: {stub.stat().st_size / 1024:.0f} КБ")
        count, sha256_bytes = _build_payload(program, PAYLOAD_ZIP)
        print(f"Упаковано файлов в архив: {count}, {PAYLOAD_ZIP.stat().st_size / 2**20:.1f} МБ")
        _append_payload(stub, PAYLOAD_ZIP, sha256_bytes, OUTPUT_EXE)
    finally:
        for temporary in (STUB_EXE, PAYLOAD_ZIP):
            temporary.unlink(missing_ok=True)
    return OUTPUT_EXE


def main() -> None:
    """Точка входа для сборки установщика из командной строки."""
    try:
        result = build_installer()
    except (OSError, subprocess.CalledProcessError) as error:
        sys.exit(f"Установщик не собран: {error}")
    print(f"Готово: {result}, {result.stat().st_size / 2**20:.1f} МБ")


if __name__ == "__main__":
    main()
