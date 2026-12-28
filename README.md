<div align="center">

<img src="assets/banner.svg" alt="ReWin — Снимок твоей Windows в один файл" width="100%" />

<br/>

[![Download Latest](https://img.shields.io/github/v/release/Lasckuer/ReWin?label=%D0%A1%D0%BA%D0%B0%D1%87%D0%B0%D1%82%D1%8C%20ReWin.exe&style=for-the-badge&color=5B8DEF)](https://github.com/Lasckuer/ReWin/releases/latest)
[![Windows 10/11](https://img.shields.io/badge/Windows-10%20%2F%2011-0078D4?style=for-the-badge&logo=windows11&logoColor=white)](#быстрый-старт)
[![Zero Dependencies](https://img.shields.io/badge/Размер-~316%20КБ%20·%201%20EXE-34D399?style=for-the-badge)](#зачем-нужен-rewin)
[![License: MIT](https://img.shields.io/badge/License-MIT-94A3B8?style=for-the-badge)](LICENSE)

<h3>Снимок твоей Windows в один файл. Переустановка — за один клик.</h3>

Минималистичный портативный инструмент для тех, кто часто переустанавливает Windows.<br/>
**Копируй** свои программы, настройки системы, параметры мыши, тему, Git и расширения VS Code в один `.rewin.json` файл — и **применяй** его на чистой Windows без ручной рутины.

[Возможности](#-возможности) · [Как это работает](#-как-это-работает) · [Скриншоты](#-интерфейс) · [Быстрый старт](#-быстрый-старт) · [Формат снимка](#-формат-rewinjson) · [CLI](#-командная-строка-cli)

</div>

---

## Зачем нужен ReWin?

После каждой переустановки Windows приходится делать одно и то же: качать 20 установщиков, кликать «Далее → Далее → Готово», снова включать расширения файлов, тёмную тему, классическое меню ПКМ, отключать акселерацию мыши и залипание клавиш, настраивать `git config` и ставить расширения VS Code.

Существующие инструменты решают только часть задачи:
- **Ninite / UniGetUI** ставят программы, но не переносят настройки Windows.
- **WinUtil / Win11Debloat** меняют настройки, но не умеют снять точный слепок твоей текущей системы и показать Diff.
- **WinGet Configure (DSC)** мощный, но требует вручную писать и поддерживать YAML-манифесты.

**ReWin объединяет лучшие идеи в одном файле на ~316 КБ без зависимостей:**
1. **Снимает снимок твоей живой Windows** в читаемый `.rewin.json`.
2. **На чистой Windows показывает Diff** — что уже есть, а что изменится (`Новое Win 11 → Включено`).
3. **В один клик тихо всё устанавливает и настраивает**, предварительно делая авто-бэкап.

---

## ✨ Возможности

### 1. Снимок основной Windows (`Снимок системы`)
- **Автопоиск программ через `winget export` + реестр** — ReWin сам определяет установленные программы и их точные Winget ID.
- **Добавление своих ссылок прямо в UI** — вставь прямую ссылку на `.exe` / `.msi` / `.zip` или `owner/repo` на GitHub, чтобы включить в снимок любой нестандартный софт.
- **Точное чтение 24 настроек Windows** (с показом точного пути в реестре / команды у каждой настройки):
  - **Проводник**: расширения файлов, скрытые файлы, стартовая папка («Этот компьютер» / «Главная»), классическое меню ПКМ Windows 11.
  - **Оформление**: тёмная/светлая тема системы и приложений, прозрачность Mica/Acrylic.
  - **Панель задач**: выравнивание (слева / по центру), режим поиска, виджеты, секунды в часах.
  - **Ввод (для геймеров и работы)**: точная скорость курсора (`1–20`), акселерация мыши («Повышенная точность указателя»), отключение 5×Shift (Sticky Keys), хоткей смены раскладки (`Alt+Shift` / `Ctrl+Shift`).
  - **Приватность и ИИ**: отключение **Windows Copilot**, **Windows Recall**, веб-поиска **Bing** в Пуске, минимальная телеметрия.
  - **Система**: активная схема питания (`powercfg`), история буфера обмена (`Win+V`), Игровой режим, отключение советов/рекламы Windows, длинные пути (`>260` символов).
- **Деблоат (UWP/Appx) с Diff**: фиксирует, какие встроенные пакеты Windows уже удалены (Copilot, Cortana, Bing News/Weather, Clipchamp, Solitaire и др.), и предлагает удалить их на чистой Windows.
- **Перенос конфигов (Dotfiles)**: автоматически захватывает `settings.json` Windows Terminal, `settings.json` и `keybindings.json` VS Code, профили PowerShell 5.1/7+, `.gitconfig` (с очисткой inline-токенов) и `.ssh/config` (приватные ключи никогда не захватываются и заблокированы от перезаписи).
- **Компоненты Windows и среда разработки**: режим разработчика (`Developer Mode`), **WSL / WSL2**, **Windows Sandbox**, `.NET 3.5`, `git config --global`, расширения **VS Code**, пакеты **Scoop**, **npm -g**, **pip**, **dotnet tools**, пользовательский `PATH`, шрифты и опциональные `postCommands`.

### 2. Развёртывание на чистую Windows (`Применить снимок`)
- **Drag & Drop, автоподхват с флешки и загрузка по URL / GitHub Gist** — просто перетащи `.rewin.json`, положи рядом с `ReWin.exe` или вставь ссылку (`https://...`, GitHub `blob`/`raw` или `gist:<id>`).
- **Умный Diff перед запуском** — по 4 подвкладкам (*Настройки*, *Деблоат*, *Конфиги*, *Среда*) сразу видно, что уже совпадает, а что изменится, с точным путём реестра у каждой настройки.
- **Офлайн-кэш на флешку (`Офлайн-кэш` / CLI `cache`)** — заранее выкачивает все Direct / GitHub / ZIP установщики в папку `cache/` с проверкой SHA-256 и манифестом; при установке ReWin автоматически использует локальный кэш без интернета.
- **Откат (Rollback) в UI + Точка восстановления Windows** — перед правками создаётся авто-бэкап в `%LOCALAPPDATA%\ReWin\backups\` (и опционально точка восстановления Windows). Кнопка **«Откатить бэкап»** открывает любой бэкап в том же режиме Diff для безопасного отката.
- **Устойчивость к перезагрузке (`RunOnce` чекпоинт)** — сохраняет прогресс установки в `%LOCALAPPDATA%\ReWin\resume.json` и при необходимости регистрирует автопродолжение после перезагрузки (`--resume`).
- **Генератор `autounattend.xml`** — создаёт готовый файл ответов Windows 10/11 с `FirstLogonCommands` для автозапуска `ReWin.exe apply ... --auto` сразу после чистой установки ОС.
- **Гибридный движок установки**: Winget с авто-фоллбэком на URL/GitHub, GitHub Releases API, параллельная загрузка (3 потока) с SHA-256 и ретраями, автоопределение тихих флагов (Inno Setup, NSIS, MSI, WiX Burn, InstallShield, Squirrel, 7-Zip SFX), Portable ZIP с защитой от Zip Slip.
- **Готовые пресеты** (*Базовый*, *Игровой*, *Разработка*) — можно развернуть чистую Windows даже без готового снимка.

---

## 🖼 Интерфейс

Минималистичный нативный интерфейс в стиле Windows 11 Dark (тёмный заголовок окна через Win32 DWM API, скруглённые углы, поддержка HiDPI/4K, ничего лишнего).

<table>
  <tr>
    <td align="center" width="50%">
      <b>1. Снимок текущей Windows</b><br/><br/>
      <img src="assets/screenshot-capture.png" alt="ReWin — Снимок системы" />
    </td>
    <td align="center" width="50%">
      <b>2. Живой Diff и применение на чистой Windows</b><br/><br/>
      <img src="assets/screenshot-diff.png" alt="ReWin — Применить снимок и Diff" />
    </td>
  </tr>
</table>

---

## 🔄 Как это работает

```mermaid
flowchart LR
    A["Основная Windows"] -->|1 клик: Сканировать| B["ReWin.exe"]
    B -->|Сохраняет всё| C["my-pc.rewin.json"]
    C -->|Флешка / Облако / GitHub| D["Чистая Windows"]
    D -->|Drag & Drop / Автоподхват| E["Живой Diff"]
    E -->|1 клик: Применить| F["Программы + Настройки + Среда"]
```

---

## 🚀 Быстрый старт

> **📥 Скачать готовый `ReWin.exe`:** перейди на страницу [**Releases**](https://github.com/Lasckuer/ReWin/releases/latest) и скачай `ReWin.exe` (~316 КБ, установка не требуется).

### Вариант 1: Перенести свою Windows на новую установку
1. Запусти `ReWin.exe` на текущей (настроенной) Windows.
2. На вкладке **«Снимок системы»** нажми **«Сканировать эту Windows»**.
3. При желании сними галочки с лишнего или добавь свои `.exe` / GitHub ссылки.
4. Нажми **«Сохранить снимок (.rewin.json)»** и положи файл рядом с `ReWin.exe` на флешку.
5. После переустановки Windows просто запусти `ReWin.exe` — он сам подхватит `.rewin.json`, покажет отличия и восстановит систему в один клик.

### Вариант 2: Чистая Windows без снимка
1. Запусти `ReWin.exe` → вкладка **«Применить снимок»**.
2. Выбери готовый пресет (**Базовый**, **Игровой** или **Разработка**).
3. Нажми **«Применить на эту Windows»**.

---

## 📄 Формат `.rewin.json`

Снимок сохраняется в чистый UTF-8 JSON (без `\uXXXX` вместо кириллицы) — его удобно хранить в Git или править руками в любом редакторе:

```json
{
  "schemaVersion": "2.0",
  "profileName": "Снимок MAIN-PC",
  "apps": [
    {
      "id": "chrome",
      "name": "Google Chrome",
      "source": "winget",
      "wingetId": "Google.Chrome",
      "directUrl": "https://dl.google.com/chrome/install/latest/chrome_installer.exe",
      "silentArgs": "/silent /install"
    },
    {
      "id": "sharex",
      "name": "ShareX",
      "source": "github",
      "githubRepo": "ShareX/ShareX",
      "assetPattern": "ShareX-.*-setup\\.exe$"
    },
    {
      "id": "my_portable_tool",
      "name": "My Tool",
      "source": "zip",
      "directUrl": "https://example.com/tool.zip",
      "zipDir": "MyTool",
      "zipExe": "tool.exe",
      "createShortcut": true,
      "addToPath": true
    }
  ],
  "settings": [
    { "key": "explorer.show_extensions", "name": "Расширения файлов", "value": "true", "valueDisplay": "Показаны" },
    { "key": "input.mouse_accel", "name": "Акселерация мыши (точность)", "value": "false", "valueDisplay": "Выключена" },
    { "key": "theme.apps", "name": "Тема приложений", "value": "true", "valueDisplay": "Тёмная" }
  ],
  "devEnv": {
    "gitUserName": "Lasck",
    "gitUserEmail": "you@example.com",
    "vsCodeExtensions": ["ms-python.python", "esbenp.prettier-vscode"],
    "userPathEntries": ["%USERPROFILE%\\bin"]
  }
}
```

> Если поле `silentArgs` не указывать, ReWin сам определит тип установщика (`Inno Setup`, `NSIS`, `MSI`, `WiX Burn`, `InstallShield`, `Squirrel`, `7-Zip SFX`) и подставит нужные тихие аргументы.

---

## ⌨️ Командная строка (CLI)

ReWin можно использовать в скриптах и автоматизациях:

```powershell
# Снять снимок текущей Windows без открытия окна
ReWin.exe capture -o D:\backup\my-pc.rewin.json

# Открыть локальный снимок, URL или GitHub Gist сразу в режиме Diff
ReWin.exe apply D:\backup\my-pc.rewin.json
ReWin.exe apply https://raw.githubusercontent.com/user/repo/main/my-pc.rewin.json
ReWin.exe apply gist:0123456789abcdef --auto

# Автоматически применить снимок с точкой восстановления и postCommands
ReWin.exe apply D:\backup\my-pc.rewin.json --auto --restore-point --post-commands

# Собрать офлайн-кэш всех установщиков снимка на флешку
ReWin.exe cache D:\backup\my-pc.rewin.json -o D:\backup\cache

# Сгенерировать autounattend.xml для автозапуска ReWin после чистой установки Windows
ReWin.exe unattend -o D:\autounattend.xml --snapshot my-pc.rewin.json

# Продолжить установку после перезагрузки из сохранённого чекпоинта
ReWin.exe --resume
```

---

## 🔨 Сборка из исходников

Visual Studio и .NET SDK **не нужны** — используется встроенный в Windows компилятор `csc.exe` (.NET Framework 4.8):

```cmd
git clone https://github.com/Lasckuer/ReWin.git
cd ReWin
build.bat
```

Готовый автономный файл появится в `dist\ReWin.exe` (~316 КБ).

---

## 🏗 Архитектура проекта

```text
ReWin/
├── build.bat                   # Сборка в один .exe за 1 секунду (без SDK)
├── resources/
│   ├── app.ico                 # Иконка приложения
│   ├── app.manifest            # PerMonitorV2 HiDPI + Win10/11 манифест
│   └── presets.json            # Встроенные пресеты и резервные URL
├── src/
│   ├── SystemInspector.cs      # Сканирование программ (winget export + реестр)
│   ├── SettingsEngine.cs       # Захват, Diff, применение, бэкап и Restore Point (24 настройки)
│   ├── DevEnvEngine.cs         # Git, VS Code, User PATH, Scoop, npm, pip, dotnet tools, шрифты
│   ├── DebloatAndFeatures.cs   # Деблоат UWP/Appx + компоненты Windows (WSL2, Sandbox, DevMode)
│   ├── DotfilesAndAutomation.cs# Конфиги (Dotfiles), чекпоинты RunOnce и генератор autounattend.xml
│   ├── InstallerInspector.cs   # Детектор сигнатур установщиков (ASCII + UTF-16)
│   ├── ApplyEngine.cs          # Гибридный установщик + офлайн-кэш + полный пайплайн
│   ├── DwmHelper.cs            # Нативный тёмный заголовок и скругления Windows 11
│   ├── ThemeResources.cs       # Минималистичная тёмная тема WPF
│   ├── MainWindow.cs           # Интерфейс (Snapshot + Diff + Drag & Drop)
│   └── Program.cs              # Точка входа (GUI + CLI)
└── tests/
    └── ReWinTests.cs           # Автотесты (Diff, JSON, HTTP + SHA-256 + retry, Zip Slip)
```

---

## 📄 Лицензия

Распространяется под лицензией [MIT](LICENSE).
