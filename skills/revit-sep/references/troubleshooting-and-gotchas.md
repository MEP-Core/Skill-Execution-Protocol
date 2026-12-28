# SEP — Типовые грабли, диагностика, шаблоны и деплой

## 1. PowerShell 5.1 и вызов `sep.exe`

- **Проблема с `PATH` в текущей сессии:** если `sep.exe` добавлен в пользовательский `PATH` недавно, старый родительский процесс терминала может ещё не видеть голую команду `sep`. Всегда безопаснее вызывать:
  ```powershell
  & "$env:LOCALAPPDATA\RevitSEP\cli\sep.exe" instances
  ```
- **Проблема кавычек в `--code`:** Windows PowerShell 5.1 при передаче аргументов внешнему `.exe` съедает двойные кавычки и ломает интерполяцию `$"..."` внутри `--code "..."`.
  - **Правило:** используй `--code` только для тривиальных однострочников без вложенных кавычек (`--code "return Doc.Title;"`). Во всех остальных случаях сохраняй скрипт в `$env:TEMP\sep_task.cs` через `write_file` (UTF-8) и передавай `--file "$env:TEMP\sep_task.cs"`.
- **Никаких `&&` / `||` в Windows PowerShell 5.1:** разделяй команды через `;` и проверяй `$LASTEXITCODE`.

---

## 2. Стандартные русские шаблоны Revit (`.rte`)

Путь: `C:\ProgramData\Autodesk\RVT <Year>\Templates\Russian\` (проверено для `2023`, `2024`, `2025`):

| Назначение | Имя файла шаблона |
|---|---|
| Архитектура (по умолчанию) | `DefaultRUSRUS.rte` |
| Строительство | `Construction-DefaultRUSRUS.rte` |
| Несущие конструкции (КР) | `Structural Analysis-DefaultRUSRUS.rte` |
| Системы (общий ИОС) | `Systems-DefaultRUSRUS.rte` |
| Механика / ОВ | `Mechanical-DefaultRUSRUS.rte` |
| Водоснабжение и канализация / ВК | `Plumbing-DefaultRUSRUS.rte` |
| Электрика / ЭОМ | `Electrical-DefaultRUSRUS.rte` |
| Сборный железобетон | `Precast Detailing-DefaultMetricRUS.rte` |

Пример создания проекта по шаблону «Строительство» в конкретном Revit (работает прямо с экрана «Главная»):
```powershell
& "$env:LOCALAPPDATA\RevitSEP\cli\sep.exe" docs new_project --pid <PID> --template "C:\ProgramData\Autodesk\RVT 2024\Templates\Russian\Construction-DefaultRUSRUS.rte"
```

---

## 3. Критичные грабли Revit API, найденные на практике

### 3.1. Окна и двери не вырезают проём в стене (`FindInserts == 0`)
- **Причина:** если в одной транзакции продублировать `FamilySymbol` (`baseSym.Duplicate(...)`), активировать его (`sym.Activate()`), поменять `Width`/`Height` и **сразу** вызвать `Doc.Create.NewFamilyInstance(pt, sym, hostWall, level, ...)`, Revit вставляет семейство **без генерации выреза в стене**.
- **Решение:** обязательно вызывать **`Doc.Regenerate()` ПОСЛЕ настройки/активации всех `FamilySymbol` и ДО первого `NewFamilyInstance(...)`!**
- **Проверка:** после вставки и `Doc.Regenerate()` сверять:
  1. `hostWall.FindInserts(true, true, true, true).Count > 0`
  2. Наружную ориентацию `fi.FacingOrientation.DotProduct(expectedOutward) > 0` (иначе вызывать `fi.flipFacing()`).
- Для стандартного русского семейства окон `Фиксированные` материал рамы/переплёта задаётся тремя параметрами: `"Внутренний материал каркаса"`, `"Наружный материал каркаса"` и **`"Переплет"`** (не содержит слова `"материал"`!).

### 3.2. Редактирование слоёв перекрытия (`FloorType`)
- `CompoundStructure.CreateSimpleCompoundStructure(...)` ставит `EndCapCondition.Exterior`, из-за чего `floorType.SetCompoundStructure(cs)` падает с `ArgumentException: Input compound structure has wrong EndCap condition`.
- **Решение:** бери существующую структуру и меняй слои на месте:
  ```csharp
  var cs = floorType.GetCompoundStructure();
  cs.SetLayers(new List<CompoundStructureLayer> {
      new CompoundStructureLayer(Sep.MM(180), MaterialFunctionAssignment.Structure, matId)
  });
  cs.SetNumberOfShellLayers(ShellLayerType.Exterior, 0);
  cs.SetNumberOfShellLayers(ShellLayerType.Interior, 0);
  floorType.SetCompoundStructure(cs);
  ```

### 3.3. Отличия Revit API между версиями (`2021 / 2023` vs `2024 / 2025`)
- **Платформа:** Revit 2021 / 2023 / 2024 работают на `.NET Framework 4.8`; Revit 2025 — на `.NET 8`.
- **`ElementId`:**
  - В Revit 2021–2023: `id.IntegerValue` (`int`), конструктор `new ElementId(int)`.
  - В Revit 2024–2025: `id.Value` (`long`), конструктор `new ElementId(long)` (`IntegerValue` устарел в 2024 и удалён в 2025).
  - Кросс-версионный безопасный приём в скрипте: `id.ToString()` для вывода/сравнения, либо проверять `sep api "ElementId"` для целевой версии.
- **`BuiltInCategory`:** некоторые перечисления меняются между релизами (например, `OST_StairsRailingRails` отсутствует в 2025 — используй `OST_StairsRailing`, `OST_StairsRailingBaluster`, `OST_RailingHandRail`, `OST_RailingTopRail`).

---

## 4. Диагностика зависаний (`uiState: "Busy"`) и стартовых окон

1. Если `sep exec` или `sep docs` завис по таймауту (`The operation was canceled`), **не перезапускай скрипт вслепую**:
   - Выполни `sep instances` и `sep dialogs`.
   - Если `uiState == "Busy"` и в `blockingDialogs` есть окно (например, предупреждение или подтверждение плагина) — сообщи пользователю точный заголовок окна и версию Revit.
   - Никогда не убивай процесс `Revit.exe` пользователя без его явного согласия!
2. При одновременном запуске нескольких версий Revit используй `sep launch 2023,2024,2025 --keep-alive` (один daemon) + `sep wait 2023,2024,2025 --timeout 600` (`NotificationTimeoutSeconds: 25`), чтобы агент не «залипал» после закрытия цепочки диалогов пользователем.

---

## 5. Сборка, цифровая подпись (без окна «Надстройка без подписи») и перенос на другой ПК

1. **Одноразовая установка локального сертификата Authenticode (1 клик «Да» в окне Windows):**
   ```powershell
   & "E:\_работа\Проекты C#\RevitGeminiBimPlugin\setup_sep_cert.ps1"
   ```
   Создаёт 10-летний сертификат `CN=Revit SEP Local Publisher` (SHA-256) в `CurrentUser\My`, экспортирует `.cer` и устанавливает его в `CurrentUser\TrustedPublisher` и `CurrentUser\Root`.
2. **Полная сборка, автоподпись и установка во все версии (`2021 / 2023 / 2024 / 2025` + `sep.exe`):**
   ```powershell
   & "E:\_работа\Проекты C#\RevitGeminiBimPlugin\build_and_deploy.ps1" -Deploy
   ```
   - Перед обновлением закрой соответствующие версии Revit (открытый Revit блокирует файл `RevitSep.Addin.dll` в `%LocalAppData%\RevitSEP\addin\R<Year>\`).
   - Для сборки выборочных версий: `-Versions @("2023","2024","2025") -Deploy`.
   - Если сертификат `CN=Revit SEP Local Publisher` установлен, скрипт автоматически подписывает каждую `RevitSep.Addin.dll` и выводит `Signed R<Year> DLL -> Status: Valid`.
3. **Развёртывание на другом ПК:** достаточно один раз запустить `setup_sep_cert.ps1` и `build_and_deploy.ps1 -Deploy` (или перенести папку `dist\` и установить `.cer` в `Root` + `TrustedPublisher`), а папку `%LocalAppData%\RevitSEP\cli` добавить в пользовательский `PATH`.
