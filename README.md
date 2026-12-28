<p align="center">
  <img src="docs/assets/sep_logo.jpg" alt="SEP Logo" width="120" style="border-radius: 20px;" />
</p>

<h1 align="center">SEP — Skill-Execution Protocol for Autodesk Revit</h1>

<p align="center">
  <strong>Прямое управление Autodesk Revit (2021 / 2023 / 2024 / 2025) из любой ИИ-модели через локальный CLI + Roslyn + модульные Markdown-скиллы — без тяжёлого MCP.</strong>
</p>

<p align="center">
  <img src="https://img.shields.io/badge/Revit-2021%20%7C%202023%20%7C%202024%20%7C%202025-F28C28?style=flat-square" alt="Revit Versions" />
  <img src="https://img.shields.io/badge/.NET-4.8%20%2F%208.0-151C28?style=flat-square" alt=".NET" />
  <img src="https://img.shields.io/badge/Version-v1.0.0-22C55E?style=flat-square" alt="Version" />
  <img src="https://img.shields.io/badge/License-MIT-64748B?style=flat-square" alt="License" />
</p>

---

## Зачем нужен SEP?

Классические MCP-серверы для Revit загружают в контекст модели десятки однотипных JSON-схем, тратят токены на каждый запрос и всё равно упираются в нехватку конкретных методов API.

**Skill-Execution Protocol (SEP)** меняет подход:
- **Один прямой кодовый мост к Revit API** (`sep.exe` → Windows Named Pipe → `ExternalEvent` → встроенный компилятор **Roslyn C#**).
- **Модульные Markdown-скиллы (`SKILL.md`)** с проверенными BIM-стандартами, формулами и рецептами — модель читает только то, что реально нужно для текущей задачи.
- **Работает с любой моделью и любым агентом:** Antigravity, Claude Code, OpenAI Codex, Cursor, Gemini CLI, Windsurf, а для клиентов без терминала (например, Claude Desktop) встроен тонкий 5-туловый fallback `sep mcp`.
- **Самообучающееся подключение (`sep connect`):** достаточно сказать любой модели *«подключись к Revit через SEP»* — SEP сам отдаст ей протокол, список открытых версий Revit и включённые пользователем скиллы.

---

## Возможности и интерфейс

<table>
  <tr>
    <td align="center" width="50%">
      <strong>Платформа в трее (SEP Hub)</strong><br/>
      <sub>Выбор нужных скиллов → «ОК» → автоматическое скачивание с GitHub и раскладка во все найденные ИИ-агенты + проверка обновлений при старте</sub><br/><br/>
      <img src="docs/assets/sep_tray_release.png" alt="SEP Tray Platform" width="330" />
    </td>
    <td align="center" width="50%">
      <strong>Пристыкованная панель в Revit (DockablePane)</strong><br/>
      <sub>Живой статус подключения и понятный журнал действий ИИ прямо рядом со Свойствами и Диспетчером проекта</sub><br/><br/>
      <img src="docs/assets/sep_panel_preview.png" alt="SEP Dockable Panel in Revit" width="330" />
    </td>
  </tr>
</table>

### Ключевые фишки v1.0.0
- **Мультиверсионность из коробки:** одновременная работа сразу с несколькими запущенными копиями **Revit 2021, 2023, 2024 (.NET 4.8)** и **Revit 2025 (.NET 8)** без конфликтов портов (`RevitSEP-<Year>-<PID>`).
- **Встроенный SDK `Sep.*` внутри C#-скриптов:** `Sep.MM` / `Sep.ToMM`, `Sep.Log`, `Sep.GetLinks`, `Sep.RayCastLinks` (точный Solid-промер связей с `GetTotalTransform`), `Sep.Capture3DPreview` (экспорт 3D PNG в откатываемой транзакции), `Sep.ParseDwg` (парсинг DWG через `ACadSharp` без импорта в проект), `Sep.InspectApi`.
- **Безопасный `--dry-run`:** оборачивает выполнение скрипта в `TransactionGroup` и откатывает модель, возвращая результат, логи и `failures`.
- **Автоподавление некритичных предупреждений:** не зависает на модальных окнах предупреждений Revit (`fa.DeleteAllWarnings()`), записывая их в отчёт `failures`.
- **Умный запуск `sep launch` / `sep wait` / `sep dialogs`:** мониторит последовательные окна подтверждения при старте нескольких Revit и автоматически продолжает работу сразу после готовности.
- **Цифровая подпись Authenticode:** установщик устанавливает сертификат доверия — никаких окон *«Безопасность — Надстройка без подписи»* при запуске Revit.

---

## Быстрый старт (Установка в 3 клика)

1. Скачай **`RevitSEP_Setup_v1.0.0.exe`** из раздела [**Releases**](../../releases/latest) (внутри уже встроен self-contained `.NET 8`, ничего дополнительно ставить не нужно).
2. Запусти установщик: он сам определит установленные на ПК версии Revit (`2021 / 2023 / 2024 / 2025`), установит плагин, `sep.exe`, добавит `sep` в `PATH` и запустит иконку **SEP** в трее.
3. В окне трея отметь нужные скиллы и нажми **«ОК»** — SEP скачает свежие версии с GitHub и сам разложит их во все найденные ИИ-агенты (`.agents`, Antigravity, Claude Code, Codex, Cursor, Gemini CLI, Windsurf).

### Скиллы релиза v1.0.0
| Скилл | Назначение | Репозиторий |
|---|---|---|
| **`revit-sep`** *(Ядро)* | Протокол подключения, команды CLI, SDK `Sep.*`, обход типовых граблей Revit API | Встроен в SEP (`skills/revit-sep`) |
| **`revit-ios-families`** | Создание, параметризация и проверка инженерных семейств (RFA) ИОС (ОВ, ВК, ЭОМ, СС, светильники IES) | [MEP-Core/revit-ios-families](https://github.com/MEP-Core/revit-ios-families) |
| **`revit-ios-modeling`** | Моделирование и оформление инженерных сетей (RVT) по DWG/DXF, листы, Форма 3, спецификации ADSK | [MEP-Core/revit-ios-modeling](https://github.com/MEP-Core/revit-ios-modeling) |

---

## Архитектура

```text
Любая ИИ-модель / Агент (CLI или sep mcp)
   │  sep connect / sep exec / sep docs / sep api
   ▼
sep.exe  ──(Windows Named Pipe: RevitSEP-<Year>-<PID>, length-prefixed UTF-8 JSON)──►
   ▼
RevitSep.Addin (внутри процесса Revit.exe)
   ├─ SepPipeServer (фоновый поток: ping / api_lookup даже на экране «Главная»)
   ├─ ExternalEvent → Главный UI-поток Revit API
   ├─ SepRoslynEngine (Roslyn C# + SDK Sep.* + --dry-run + FailuresProcessing)
   └─ DockablePane «SEP — Монитор ИИ» (WPF)

RevitSep.Tray.exe (платформа в системном трее)
   ├─ Выбор скиллов → «ОК» → скачивание с GitHub + автораскладка по ИИ-агентам
   ├─ Общий конфиг %LocalAppData%\RevitSEP\config.json
   └─ Проверка обновлений при запуске (GitHub Releases API)
```

---

## Основные команды CLI (`sep`)

```powershell
# Самообучающееся подключение для любой модели (инстансы + протокол + активные скиллы)
sep connect

# Список живых копий Revit и проверка открытых модальных окон
sep instances
sep dialogs

# Запуск одной или нескольких версий Revit с мониторингом диалогов
sep launch 2023,2024,2025 --keep-alive --timeout 600
sep wait 2023,2024,2025 --timeout 600

# Управление документами (работает прямо с экрана «Главная»)
sep docs list --pid <PID>
sep docs new_project --pid <PID> --template "C:\ProgramData\Autodesk\RVT 2025\Templates\Russian\Construction-DefaultRUSRUS.rte"

# Живая рефлексия по загруженной RevitAPI.dll (~20 мс)
sep api "Floor.Create" --pid <PID>

# Выполнение C#-скрипта в Revit через Roslyn (с безопасным --dry-run)
sep exec --file script.cs --summary "Построение узла" --pid <PID> --dry-run

# Скачать активные скиллы с GitHub и разложить во все локальные ИИ-агенты
sep setup-agent
```

---

## Структура репозитория и сборка из исходников

```text
Skill-Execution-Protocol/
├── RevitSep.Protocol/   # Общие контракты, Named Pipe транспорт, SepConfig и SepSkillManager
├── RevitSep.Addin/      # Плагин Revit 2021 / 2023 / 2024 (.NET 4.8) и 2025 (.NET 8) + DockablePane
├── SepCli/              # CLI-клиент sep.exe + монитор диалогов + опциональный 5-туловый sep mcp
├── RevitSep.Tray/       # Платформа в системном трее (WPF + NotifyIcon + автообновление)
├── skills/revit-sep/    # Эталонный системный скилл revit-sep (SKILL.md + references/)
├── installer/           # Скрипт установщика Inno Setup (RevitSEP.iss)
├── setup_sep_cert.ps1   # Одноразовая генерация локального сертификата Authenticode
└── build_and_deploy.ps1 # Единая сборка, подпись, деплой и упаковка RevitSEP_Setup.exe
```

### Требования для сборки
- Windows 10/11 x64, **.NET 8 / 9 SDK**
- Установленные версии Revit (или NuGet `Nice3point.Revit.Api.*`)
- **Inno Setup 6** (`winget install -e --id JRSoftware.InnoSetup`)

```powershell
# 1. (Опционально, 1 раз) Создать локальный сертификат подписи DLL
.\setup_sep_cert.ps1

# 2. Собрать все 4 версии плагина, self-contained app, подписать и упаковать установщик
.\build_and_deploy.ps1 -Deploy -BuildInstaller
```

Готовый установщик появится в `dist\installer\RevitSEP_Setup_v1.0.0.exe`.

---

## Лицензия

[MIT](LICENSE) © 2026 MEP-Core
