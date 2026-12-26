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
