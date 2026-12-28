# SEP v1.0 — Архитектура и справочник SDK `Sep.*`

## 1. Архитектура протокола (без MCP и без TCP-портов)

```text
ИИ-агент / CLI (sep.exe)
   │  Windows Named Pipe: RevitSEP-<Year>-<PID>
   │  Фрейминг: [4-byte little-endian length] + [UTF-8 JSON]
   ▼
RevitSep.Addin (внутри процесса Revit.exe)
   ├─ Фоновый поток (SepPipeServer): мгновенно отвечает на `ping`, `api_lookup` (работает и на экране «Главная»)
   ├─ Очередь + ExternalEvent: переводит `exec` и `docs` в главный UI-поток Revit API
   ├─ Roslyn C# Scripting Engine (SepRoslynEngine):
   │    • Фоновый прогрев Roslyn при старте Revit (`WarmupInBackground()`)
   │    • Автоперехват `FailuresProcessing` + автоподавление некритичных `Warning` (`fa.DeleteAllWarnings()`)
   │    • Встроенный `--dry-run` (`TransactionGroup.RollBack()`)
   └─ DockablePane «SEP — Монитор ИИ» (WPF, пристыковывается к Свойствам / Диспетчеру проекта):
        • Статус подключения (`Готов` / `Выполняет` / `Ожидает`), активный документ, живые карточки `--summary` + `Sep.Log`
```

### Ключевые пути на ПК
- Исходники решения: `E:\_работа\Проекты C#\RevitGeminiBimPlugin\RevitSep.sln`
  - `RevitSep.Protocol` (`net48;net8.0`) — контракты и транспорт Named Pipes
  - `RevitSep.Addin` (`R2021/R2023/R2024` на `net48`, `R2025` на `net8.0-windows`)
  - `SepCli` (`net8.0`) — `sep.exe` (CLI + опциональный тонкий 5-туловый `sep mcp`)
- Установленные бинарники:
  - CLI: `%LocalAppData%\RevitSEP\cli\sep.exe`
  - Addin DLLs: `%LocalAppData%\RevitSEP\addin\R{2021,2023,2024,2025}\RevitSep.Addin.dll`
  - Манифесты Revit: `%AppData%\Autodesk\Revit\Addins\{2021,2023,2024,2025}\RevitSep.addin`
  - Реестр живых инстансов (heartbeat): `%LocalAppData%\RevitSEP\instances\<PID>.json`
  - Временные проекты `new_project`: `%LocalAppData%\RevitSEP\scratch\sep_project_R<Year>_<Timestamp>.rvt`
  - Локальный сертификат подписи: `%LocalAppData%\RevitSEP\certs\RevitSepLocalPublisher.cer`

---

## 2. Полный справочник SDK `Sep.*` (внутри `sep exec`)

### Единицы и логирование
```csharp
double lenFt = Sep.MM(3500);          // 3500 мм -> футы
double lenMm = Sep.ToMM(wall.Width);  // футы -> мм
Sep.Log("Построено стен: 12 шт., перекрытий: 3 шт."); // попадает в JSON и в карточку SEP-панели
```

### Работа со связанными файлами (`RevitLinkInstance`) и лучевой промер
```csharp
// Получить связи (фильтр по подстроке имени без учёта регистра; null = все связи)
var arLinks = Sep.GetLinks("АР");

// Точный Solid-лучевой промер с учётом GetTotalTransform()
var hits = Sep.RayCastLinks(
    new XYZ(Sep.MM(5000), Sep.MM(3000), Sep.MM(1000)),
    new XYZ(Sep.MM(5000), Sep.MM(3000), Sep.MM(4500)),
    linkNameContains: "АР",
    BuiltInCategory.OST_Floors, BuiltInCategory.OST_Ceilings
);
// Каждый SepRayHit содержит: LinkName, Category, ElementName, ElementId,
// StartXmm, StartYmm, StartZmm, EndXmm, EndYmm, EndZmm
```

### 3D-превью без засорения видов модели (`Capture3DPreview`)
```csharp
var outPrefix = @"C:\Users\Zreba\.gemini\antigravity\brain\<conv-id>\scratch\preview_3d";
var eye    = new XYZ(Sep.MM(20000), Sep.MM(-12000), Sep.MM(5000));
var target = new XYZ(Sep.MM(5500),  Sep.MM(4250),   Sep.MM(2500));

// Создаёт временный 3D-вид (DetailLevel=Fine, без аннотаций), экспортирует PNG и откатывает транзакцию!
string pngPath = Sep.Capture3DPreview(
    outPrefix,
    sectionBox: null, // либо BoundingBoxXYZ для подрезки узла
    eye: eye,
    target: target,
    pixelSize: 1400,
    style: DisplayStyle.ShadingWithEdges
);
return new { pngPath };
```
После получения `pngPath` обязательно проверь картинку через `read_file`!

### Парсинг AutoCAD DWG в памяти (`ACadSharp`, без импорта в Revit)
```csharp
var dwg = Sep.ParseDwg(@"C:\path\plan.dwg");
// Доступны: dwg.Lines, dwg.Polylines, dwg.Texts, dwg.Blocks (с атрибутами и координатами), dwg.Layers
Sep.Log($"DWG: линий {dwg.Lines.Count}, полилиний {dwg.Polylines.Count}, текстов {dwg.Texts.Count}");
```

### Рефлексия по загруженной `RevitAPI.dll`
```csharp
var info = Sep.InspectApi("Pipe.Create", maxResults: 15);
return info;
```

### Надёжный шаблон подавления предупреждений внутри транзакции
Хотя `SepRoslynEngine` уже автоматически подавляет `Warning` на уровне `FailuresProcessing`, для сложных геометрических операций полезно дополнительно вешать локальный `IFailuresPreprocessor`:
```csharp
class WarningSwallower : IFailuresPreprocessor {
    public FailureProcessingResult PreprocessFailures(FailuresAccessor a) {
        a.DeleteAllWarnings();
        return FailureProcessingResult.Continue;
    }
}

using (var tx = new Transaction(Doc, "Моделирование узла")) {
    tx.Start();
    var fho = tx.GetFailureHandlingOptions();
    fho.SetFailuresPreprocessor(new WarningSwallower());
    tx.SetFailureHandlingOptions(fho);
    // ... код ...
    var status = tx.Commit();
    Sep.Log($"Транзакция завершена: {status}");
}
```
