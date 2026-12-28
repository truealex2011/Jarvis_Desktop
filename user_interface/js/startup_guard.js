// Защитный скрипт окна (ES5): работает даже без ES-модулей, importmap и Three.js.
// Держит кнопки окна живыми, пишет ошибки запуска в errors.log и заменяет вечный
// чёрный экран понятным объяснением.
(function () {
  var BOOT_TIMEOUT_MS = 10000;
  var MIN_CHROMIUM_VERSION = 94;
  var errors = [];
  var pendingLogs = [];
  var noticeShown = false;

  function callApi(name) {
    try {
      var api = window.pywebview && window.pywebview.api;
      if (api && typeof api[name] === "function") {
        var args = Array.prototype.slice.call(arguments, 1);
        return api[name].apply(api, args);
      }
    } catch (ignored) {
      return undefined;
    }
    return undefined;
  }

  function flushLogs() {
    if (!window.pywebview || !window.pywebview.api || !pendingLogs.length) return;
    while (pendingLogs.length) {
      callApi("log_ui_error", pendingLogs.shift());
    }
  }

  function recordError(text) {
    var message = String(text || "Неизвестная ошибка").slice(0, 1000);
    if (errors.length < 5) errors.push(message);
    if (window.pywebview && window.pywebview.api) {
      callApi("log_ui_error", message);
    } else {
      pendingLogs.push(message);
    }
  }

  function getChromiumVersion() {
    var match = /(?:Edg|Chrome)\/(\d+)/.exec(navigator.userAgent || "");
    return match ? parseInt(match[1], 10) : 0;
  }

  function bindFallbackButton(id, action) {
    var button = document.getElementById(id);
    if (!button) return;
    button.addEventListener("click", function () {
      if (!window.__jarvisFrameReady) action();
    });
  }

  function makeButton(label, primary, onClick) {
    var button = document.createElement("button");
    button.type = "button";
    button.textContent = label;
    button.style.cssText =
      "min-height:38px;padding:8px 18px;border-radius:10px;cursor:pointer;font:inherit;"
      + "font-size:14px;position:static;"
      + (primary
        ? "background:#ff8a3c;color:#111;border:1px solid #ff8a3c;font-weight:600;"
        : "background:rgba(255,255,255,.08);color:#fff;border:1px solid rgba(255,255,255,.22);");
    button.addEventListener("click", onClick);
    return button;
  }

  function showFailure(reason) {
    if (window.__jarvisStarted || noticeShown) return;
    noticeShown = true;
    var intro = document.getElementById("intro");
    if (!intro) return;
    intro.hidden = false;
    intro.className = "intro";
    intro.style.cssText =
      "position:fixed;inset:0;z-index:35;background:#101014;color:#f3f3f6;cursor:default;"
      + "display:flex;align-items:center;justify-content:center;padding:24px;"
      + "font-family:'Segoe UI',system-ui,sans-serif;";
    while (intro.firstChild) intro.removeChild(intro.firstChild);

    var card = document.createElement("div");
    card.style.cssText =
      "max-width:540px;width:100%;padding:28px;border-radius:18px;background:#18181f;"
      + "border:1px solid rgba(255,255,255,.14);box-shadow:0 24px 60px rgba(0,0,0,.55);";

    var title = document.createElement("h1");
    title.textContent = "Не удалось запустить интерфейс Джарвиса";
    title.style.cssText = "margin:0 0 12px;font-size:20px;font-weight:600;color:#fff;";
    card.appendChild(title);

    var version = getChromiumVersion();
    var text = document.createElement("p");
    text.style.cssText = "margin:0 0 12px;font-size:14px;line-height:1.5;color:#d0d0dc;";
    if (version && version < MIN_CHROMIUM_VERSION) {
      text.textContent =
        "На этом компьютере установлена устаревшая версия Microsoft Edge WebView2 (" + version
        + "). Для 3D-анимации и интерфейса нужна версия " + MIN_CHROMIUM_VERSION
        + " или новее. Обновите WebView2 Runtime с сайта Microsoft и запустите Джарвиса снова.";
    } else {
      text.textContent = reason
        || "Скрипты окна не успели загрузиться. Проверьте, что установлен актуальный "
        + "Microsoft Edge WebView2 Runtime, и загляните в файл errors.log.";
    }
    card.appendChild(text);

    if (errors.length) {
      var details = document.createElement("pre");
      details.textContent = errors.join("\n");
      details.style.cssText =
        "margin:0 0 16px;padding:12px;border-radius:10px;background:#0f0f14;color:#ffbd8a;"
        + "font:12px/1.45 Consolas,monospace;white-space:pre-wrap;word-break:break-word;"
        + "max-height:140px;overflow:auto;border:1px solid rgba(255,138,60,.25);";
      card.appendChild(details);
    }

    var meta = document.createElement("p");
    meta.textContent = "Версия WebView2: " + (version || "не определена")
      + " · Подробности: %LOCALAPPDATA%\\Jarvis\\errors.log";
    meta.style.cssText = "margin:0 0 18px;font-size:12px;color:#8c8c9e;";
    card.appendChild(meta);

    var actions = document.createElement("div");
    actions.style.cssText = "display:flex;gap:10px;justify-content:flex-end;flex-wrap:wrap;";
    actions.appendChild(makeButton("Попробовать снова", false, function () {
      location.reload();
    }));
    actions.appendChild(makeButton("Закрыть", true, function () {
      var result = callApi("window_close");
      if (result === undefined) window.close();
    }));
    card.appendChild(actions);
    intro.appendChild(card);
  }

  bindFallbackButton("window-minimize", function () { callApi("window_minimize"); });
  bindFallbackButton("window-maximize", function () { callApi("window_toggle_maximize"); });
  bindFallbackButton("window-close", function () {
    var result = callApi("window_close");
    if (result === undefined) window.close();
  });

  window.addEventListener("pywebviewready", flushLogs);

  window.addEventListener("error", function (event) {
    if (window.__jarvisStarted) return;
    var target = event && event.target;
    if (target && target !== window && target.tagName === "SCRIPT") {
      recordError("Не загрузился скрипт: " + (target.src || "module"));
      showFailure(
        "Не удалось загрузить скрипт интерфейса. Возможно, антивирус или устаревший "
        + "WebView2 заблокировали запуск."
      );
      return;
    }
    var msg = event && event.message ? event.message : "Ошибка выполнения JavaScript";
    if (event && event.filename) msg += " (" + event.filename + ":" + (event.lineno || 0) + ")";
    recordError(msg);
    setTimeout(function () { showFailure(msg); }, 400);
  }, true);

  window.addEventListener("unhandledrejection", function (event) {
    if (window.__jarvisStarted) return;
    var reason = event && event.reason;
    var msg = reason && reason.message ? reason.message : String(reason || "Promise rejected");
    recordError(msg);
  });

  setTimeout(function () {
    if (!window.__jarvisStarted) {
      recordError("Тайм-аут запуска интерфейса (" + BOOT_TIMEOUT_MS + " мс)");
      showFailure("");
    }
  }, BOOT_TIMEOUT_MS);
})();
