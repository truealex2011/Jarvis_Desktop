"""Проверки понятных сообщений при ошибках запуска Джарвиса."""

import main


def _make_dll(tmp_path):
    dll = tmp_path / "pythonnet" / "runtime" / "Python.Runtime.dll"
    dll.parent.mkdir(parents=True)
    dll.write_bytes(b"MZ")
    return dll


def test_missing_python_runtime_dll_is_explained(tmp_path):
    error = RuntimeError("Failed to resolve Python.Runtime.Loader.Initialize from x")
    message = main.explain_startup_error(error, tmp_path, tmp_path / "errors.log")
    assert "Python.Runtime.dll" in message
    assert "антивирус" in message
    assert "Jarvis_Setup.exe" in message


def test_blocked_python_runtime_dll_is_explained(tmp_path):
    dll = _make_dll(tmp_path)
    with open(f"{dll}:Zone.Identifier", "w", encoding="ascii") as stream:
        stream.write("[ZoneTransfer]\r\nZoneId=3\r\n")
    error = RuntimeError(f"Failed to resolve Python.Runtime.Loader.Initialize from {dll}")
    message = main.explain_startup_error(error, tmp_path, tmp_path / "errors.log")
    assert "заблокировала" in message
    assert "Разблокировать" in message
    assert "Jarvis_Setup.exe" in message


def test_unblocked_dotnet_failure_mentions_dotnet(tmp_path):
    dll = _make_dll(tmp_path)
    error = RuntimeError(f"Failed to resolve Python.Runtime.Loader.Initialize from {dll}")
    message = main.explain_startup_error(error, tmp_path, tmp_path / "errors.log")
    assert ".NET Framework" in message
    assert "errors.log" in message


def test_chained_webview2_error_is_explained(tmp_path):
    root = RuntimeError("CoreWebView2 environment failed")
    wrapped = RuntimeError("start failed")
    wrapped.__cause__ = root
    message = main.explain_startup_error(wrapped, tmp_path, tmp_path / "errors.log")
    assert "WebView2" in message


def test_generic_error_keeps_default_message(tmp_path):
    log = tmp_path / "errors.log"
    message = main.explain_startup_error(ValueError("boom"), tmp_path, log)
    assert "Джарвис не запустился" in message and str(log) in message


def test_fix_web_mime_types_overrides_broken_registry():
    import mimetypes
    import bottle
    from pathlib import Path

    mimetypes.init()
    mimetypes._db.types_map[True][".js"] = "text/plain"
    main.fix_web_mime_types()
    js_folder = Path(__file__).resolve().parent.parent / "user_interface" / "js"
    response = bottle.static_file("app.js", root=str(js_folder))
    content_type = response.get_header("Content-Type")
    assert content_type.startswith("text/javascript")
    assert mimetypes.guess_type("scene.mjs")[0] == "text/javascript"
    assert mimetypes.guess_type("photo.webp")[0] == "image/webp"


def test_startup_guard_loads_before_app_module():
    from pathlib import Path

    page = (Path(__file__).resolve().parent.parent / "user_interface" / "index.html").read_text(
        encoding="utf-8"
    )
    assert page.index('src="js/startup_guard.js"') < page.index('type="module" src="js/app.js"')


def test_log_ui_error_writes_safely(caplog):
    from app.window_api import WindowApi

    api = WindowApi(None, None, None, None, None, None, None, lambda *a, **kw: None)
    with caplog.at_level("ERROR"):
        api.log_ui_error("line1\n" + "x" * 2000)
    assert "Ошибка в окне:" in caplog.text
    assert "\n" not in caplog.records[-1].getMessage()
    assert len(caplog.records[-1].getMessage()) <= 1520


def test_low_spec_mode_setting_is_saved_and_validated(tmp_path):
    from app.settings import SettingsStore

    store = SettingsStore(tmp_path)
    assert store.get("low_spec_mode") is False
    store.update({"low_spec_mode": True})
    assert SettingsStore(tmp_path).get("low_spec_mode") is True
