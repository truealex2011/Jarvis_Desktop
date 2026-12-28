<p align="center">
  <img src="docs/readme/banner.webp" alt="Jarvis — personal AI desktop assistant for Windows" width="100%">
</p>

<p align="center">
  <a href="README.md">Русский</a> &nbsp;•&nbsp; <b>English</b>
</p>

<p align="center">
  <a href="https://github.com/truealex2011/Jarvis_Desktop/stargazers"><img src="https://img.shields.io/github/stars/truealex2011/Jarvis_Desktop?style=for-the-badge&color=ff8a3c&labelColor=1a1a1f" alt="GitHub stars"></a>
  <a href="https://github.com/truealex2011/Jarvis_Desktop/releases/latest"><img src="https://img.shields.io/github/v/release/truealex2011/Jarvis_Desktop?style=for-the-badge&color=ff8a3c&labelColor=1a1a1f" alt="Latest release"></a>
  <a href="https://github.com/truealex2011/Jarvis_Desktop/releases"><img src="https://img.shields.io/github/downloads/truealex2011/Jarvis_Desktop/total?style=for-the-badge&color=2ea44f&labelColor=1a1a1f" alt="Downloads"></a>
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-ff8a3c?style=for-the-badge&labelColor=1a1a1f&logo=windows11&logoColor=white" alt="Windows 10 and 11">
  <img src="https://img.shields.io/badge/3D-Three.js-ff8a3c?style=for-the-badge&labelColor=1a1a1f&logo=threedotjs&logoColor=white" alt="Three.js">
  <a href="https://github.com/truealex2011/Jarvis_Desktop/actions/workflows/tests.yml"><img src="https://img.shields.io/github/actions/workflow/status/truealex2011/Jarvis_Desktop/tests.yml?branch=main&style=for-the-badge&label=CI&labelColor=1a1a1f" alt="GitHub Actions CI status"></a>
  <img src="https://img.shields.io/badge/tests-1750%2B-2ea44f?style=for-the-badge&labelColor=1a1a1f" alt="1750+ automated tests">
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-GPL--3.0-2ea44f?style=for-the-badge&labelColor=1a1a1f" alt="GPL-3.0 license"></a>
</p>

<p align="center">
  <b>A personal AI desktop assistant for Windows.<br>
  Procedural Three.js robots and intro (zero pre-made 3D assets), custom local ML intent classifier,<br>
  voice &amp; wake word, 91 safe agent tools, SQLite memory, and 8 offline 3D/board games.</b>
</p>

<p align="center">
  <a href="https://truealex2011.github.io/Jarvis_Desktop/demo/"><b>▶ Try Live in Browser</b></a>
  &nbsp;•&nbsp;
  <a href="https://github.com/truealex2011/Jarvis_Desktop/releases/latest/download/Jarvis_Setup.exe"><b>⬇ Download Installer (432 MB)</b></a>
  &nbsp;•&nbsp;
  <a href="#features">Features</a>
  &nbsp;•&nbsp;
  <a href="#architecture">Architecture</a>
  &nbsp;•&nbsp;
  <a href="CHANGELOG.md">Changelog</a>
</p>

> [!NOTE]
> The app UI and voice recognition currently target **Russian**, while the codebase, architecture, procedural 3D engine, and **OpenAI-compatible provider layer** (DeepSeek, Groq, Ollama, LM Studio, OpenRouter, GigaChat, Alice AI) are open to everyone.

<p align="center">
  <img src="docs/readme/live/intro.webp" alt="Real-time Three.js armor assembly intro" width="100%">
</p>
<p align="center"><sub>Not a video file — every armor plate, visor lift, and eye glow is generated and animated in real time with Three.js.</sub></p>

## Seven Procedural 3D Agents

<p align="center">
  <img src="docs/readme/live/agents.webp" alt="Seven procedural 3D agents generated with Python + Three.js" width="100%">
</p>

Every voice persona has its own 3D robot generated purely by code (`tools/build_armour.py`) — zero external `.glb`/`.obj` models. The active agent watches your cursor on the home screen and sits across from you in chess.

## Features

- **Any AI via API key** — works with any OpenAI-compatible endpoint (DeepSeek, Groq, Ollama, LM Studio, OpenRouter, custom headers) plus built-in GigaChat (including image vision & generation).
- **Documents & media from one sentence** — PowerPoint (`.pptx`) with Wikimedia Commons photos & author credits, Word essays (`.docx`), Excel spreadsheets (`.xlsx`) with charts & safe formulas, narrated slideshows/videos (PyAV), standalone offline HTML quizzes/flashcards/calculators, QR codes.
- **Voice & wake word** — offline wake-word detection via **Vosk** (microphone off by default), optional Fish Audio streaming TTS & cloud STT refinement, local **Piper TTS** fallback (`dmitri`, `ruslan`, `irina`), and optional XTTS-v2 voice cloning.
- **Local memory (SQLite)** — remembers facts, interests, custom voice macros, habits, notes, repeating reminders, tasks, expenses, and chat history. Everything is viewable, editable, and erasable (`DELETE` + `VACUUM`).
- **8 offline games** — 3D chess (Web Worker AI with 4 difficulty levels & opening commentary), Russian checkers, tic-tac-toe, connect four, memory pairs, minesweeper, word guess, and a Pomodoro timer.
- **Low-spec PC mode** — toggle on first launch or in **Settings → Look** to replace real-time 3D with a lightweight H.264 intro video (`intro_lite.mp4`), crisp transparent sphere image (`orb_lite.webp`), and static robot portrait — keeping voice, AI, commands, and games fully intact.
- **3 themes & custom frameless window** — Graphite, Crimson Gold, and Plum with glassmorphic backdrops, `Ctrl+K` command palette, and real-time CPU/RAM chart.
- **Security by design** — permission modes (`allow`, `most`, `important`, `ask`), prompt-injection isolation (`returns_untrusted` taint tracking), screen-only confirmation for AI-generated Python scripts (`script_runner.exe` subprocess with stripped env), Windows DPAPI key encryption, recycle-bin deletes, and automatic document backups.

<p align="center">
  <img src="docs/readme/live/chess.webp" alt="3D chess with procedural pieces and Web Worker AI" width="100%">
</p>

## Architecture

```mermaid
flowchart LR
    A["Voice or Text"] --> B{"Local numpy ML<br>intent model"}
    B -- "simple command" --> C["Runs offline<br>instantly"]
    B -- "complex task" --> D["Cloud/Local LLM<br>91 typed tools"]
    D --> E{"Permission<br>required?"}
    E -- "yes" --> F["Asks user"]
    E -- "no" --> G["Files, docs, media,<br>apps, web"]
    F --> G
    G --> H["Voice + Chat reply"]
    C --> H
```

- **UI:** `pywebview` + WebView2, custom frameless window, vanilla HTML/CSS/JS + Three.js `0.187.0`.
- **Fast local NLU:** custom logistic regression in pure `numpy` (hashed char 3–5 n-grams, words, bigrams, Adam optimizer) with online retraining on user corrections.
- **Agent loop:** up to 150 steps, repeat-loop guard, lazy tool-group loading (`media`, `games`, `study`, `tasks`, `files`), strict argument validation.
- **Custom Windows installer (`Jarvis_Setup.exe`):** built with native C# WPF (`.NET Framework 4.x`, zero external runtime) featuring the live 35-frame sphere, cursor-tracking robot, SHA-256 payload check, clean extraction without `Zone.Identifier` blocks, and matching dark uninstaller.

## Quick Start

### Windows Installer (recommended)
Download [`Jarvis_Setup.exe`](https://github.com/truealex2011/Jarvis_Desktop/releases/latest/download/Jarvis_Setup.exe) (432 MB), choose any folder, and launch. No Python required. On older laptops, enable **Low-spec PC mode** on the welcome screen or in Settings.

<p align="center">
  <img src="docs/readme/installer.png" alt="Custom WPF installer with live orb and cursor-tracking robot" width="760">
</p>

### From Source (Python 3.12)
```powershell
git clone https://github.com/truealex2011/Jarvis_Desktop.git
cd Jarvis_Desktop
python -m venv .venv
.\.venv\Scripts\python.exe -m pip install -r requirements.txt
.\start_jarvis.bat
```

### Tests
```powershell
.\.venv\Scripts\python.exe -m pytest
node tests\check_games.js
```

1,750+ automated checks — including AST code-quality rules and strict test isolation (`tests/conftest.py` blocks real apps/files/network).

---

<p align="center">
  If you find this project cool or useful, consider giving it a ⭐ on GitHub!
  <br><sub>Built by <a href="https://github.com/truealex2011">truealex2011</a> • <a href="LICENSE">GPL-3.0 License</a> • Fan-made robot homage, not affiliated with Marvel.</sub>
</p>
