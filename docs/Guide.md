# Руководство по ProjectShockGL

ProjectShockGL — движок на C# для небольших трёхмерных игр с редактором уровней. Основной способ работы: подготовить ресурсы, определить игровые сущности в C#, затем собрать пространство и связи между сущностями в редакторе.

Руководство объясняет устройство систем, способы обращения к ним и ограничения текущей реализации. Его можно читать последовательно или использовать оглавление для конкретной задачи. Примеры относятся к условной игре `DemoGame`, не задают обязательную архитектуру и используют имена ресурсов, которые нужно подготовить в своём Content. Скриншоты пока не включены.

## Оглавление

1. [Возможности и ограничения](#limits)
2. [Подключение и запуск](#start)
3. [Устройство и игровой цикл](#architecture)
4. [Объекты, компоненты и жизненный цикл](#lifecycle)
5. [Content и настройки](#content)
6. [Уровни и редактор](#editor)
7. [Geometry, BrushBox и Details](#geometry)
8. [Сущности, Inputs и Outputs](#logic)
9. [Ассеты, GUID и префабы](#assets)
10. [Время, ввод и корутины](#time)
11. [Физика](#physics)
12. [Камеры и мониторы](#cameras)
13. [Рендер и шейдеры](#render)
14. [Освещение](#lighting)
15. [UI](#ui)
16. [Частицы](#particles)
17. [Звук](#audio)
18. [Сохранения и OxygenGL](#saves)
19. [Отладка и публикация](#release)
20. [Карта исходников](#sources)

<a id="limits"></a>
## 1. Возможности и ограничения

Движок позволяет собрать уровень из моделей и брашей, добавить физические объекты, связать события сущностей, подготовить UI, освещение, частицы и звук. API развивается; неизменность интерфейсов между будущими версиями не обещана.

Различайте отсутствие возможности, ограничение реализации и правило работы. Скелетная анимация пока отсутствует; лимит света связан с рендерером; запрет движения статичного объекта — намеренный контракт.

| Область | Что учитывать сейчас |
| --- | --- |
| Платформы | Основная проверенная среда — Windows, .NET 8, OpenGL 3.3. Остальные ОС и консоли отдельно не проверены |
| Модели | OBJ. Нет импорта FBX, glTF/GLB, скелетов и анимационных клипов |
| Иерархия | Общего Parent–Child для объектов нет. Attach передаёт позицию и вращение, без масштаба |
| Физика | Box / Sphere / Capsule; нет MeshCollider. CharacterController не является динамическим телом Bepu |
| Свет | Realtime без динамических теней; запечённый свет и настраиваемое число отскоков GI для статичных поверхностей. Нет Light Probes и Mixed |
| Лимит света | Один основной Directional и до 16 локальных Realtime Point/Spot в стандартном рендере. Это не подбор ближайших источников для каждого меша |
| Видимость | Есть отсечение частиц по камере. Нет общего Occlusion Culling и frustum-отсечения обычных мешей, статичных батчей и Details |
| Прозрачность | Alpha-смешивание с сортировкой; пересекающиеся поверхности могут иметь ошибки порядка. Частицы сортируются внутри эмиттера |
| UI | Одна точка Anchor, нет Anchor Min/Max и полноценного автоматического layout. Растровый текст без rich text, Bold/Italic и подбора FontSize |
| Звук | WAV целиком в памяти. Нет streaming, FMOD и расчёта реальной акустики по стенам |
| Ресурсы | Кэш Content живёт до явной очистки; автоматической выгрузки неиспользуемых ресурсов между уровнями нет |
| Загрузка | Смена уровня синхронная. Игра и редактор запускаются отдельно, встроенного Play нет |
| Упаковка | Открытая папка Content, без pak |

Допустимые размеры уровня и число объектов нужно измерять на своей игре. Неизмеренный предел не является ни гарантией производительности, ни доказанной непригодностью. Отложенные возможности находятся в [TODO](../TODO.md).

<a id="start"></a>
## 2. Подключение и запуск

### 2.1. Проекты

- ProjectShockGL — библиотека движка.
- ProjectOxygenGL — необязательная игровая архитектура: игрок, персонаж, порядок запуска уровней и интеграция сохранений.
- ProjectShockGLEditor — редактор. Его проект ссылается также на OxygenGL для доступности типов; ядро от него не зависит.
- StarterContent — начальные ресурсы, tests — проверки.

Требуются .NET SDK 8, NuGet для первого восстановления и OpenGL 3.3:

```powershell
dotnet build ProjectShockGL.sln
```

### 2.2. Минимальная игра на ядре

Создайте исполняемый проект .NET 8 со ссылкой ProjectReference на ProjectShockGL.csproj. Скопируйте StarterContent в Content своей игры. Базовый Game.Load загружает стандартный профиль постобработки и шейдеры: полностью пустой Content для старта не подходит.

Точка входа Program.cs:

```csharp
using ProjectShockGL;
using EngineGame = ProjectShockGL.Core.Game;

Settings.Initialize(isEditor: false);
EngineGame.Initialize();
Application.Run();
```

Класс игры в сборке DemoGame:

```csharp
namespace DemoGame;

public class Game : ProjectShockGL.Core.Game
{
    protected override void Load()
    {
        base.Load();
        ProjectShockGL.LevelManager.Load("FirstRoom");
    }
}
```

Карту Content/Levels/FirstRoom.level предварительно создайте редактором. Ядро не создаёт персонажа автоматически: его и активную камеру определяет ваша игра или OxygenGL.

DefaultSettings.ini возле exe:

```ini
[Window]
Width=1280
Height=720
Mode=Windowed
CanResize=true
VSync=true
[Application]
IsDebug=true
[Game]
Name=DemoGame
Class=DemoGame.Game, DemoGame
PostProcessingProfile=Default
SaveDirectory=Saves
[Content]
Path=Content
CustomPath=
[Audio]
Groups=Mixer
```

В Class указаны полное имя типа и имя сборки. Тип должен иметь конструктор без параметров. Groups=Mixer предполагает Content/Audio/Mixer.json из StarterContent; без этой настройки остаётся Master.

В этот же DefaultSettings.ini добавьте слои с прежними номерами:

```ini
[Layers]
0=Default
1=Player
2=Trigger
```

Копирование файлов настраивается в .csproj:

```xml
<ItemGroup>
  <None Update="DefaultSettings.ini">
    <CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory>
    <CopyToPublishDirectory>Always</CopyToPublishDirectory>
  </None>
</ItemGroup>
```

Content тоже копируется с сохранением структуры либо подключается из исходного каталога через CustomPath.

### 2.3. Редактор своей игры

В EditorSettings.ini задайте ссылку на общий файл и отличия редактора:

```ini
[Settings]
DefaultPath=D:\Games\DemoGame\DefaultSettings.ini
[Game]
Class=ProjectShockGLEditor.Game, ProjectShockGLEditor
[Window]
Icon=Icons/Editor.png
Mode=Windowed
StartMaximized=true
[Application]
IsDebug=true
```

DefaultPath может быть абсолютным или относительным к EditorSettings.ini рядом с exe. При разработке путь должен вести к исходному DefaultSettings.ini игры. В опубликованном комплекте оба ini находятся рядом, поэтому используется DefaultPath=DefaultSettings.ini. Игровые классы, слои, Content и аудиогруппы наследуются; повторять их не нужно.

```powershell
dotnet run --project ProjectShockGLEditor/ProjectShockGLEditor.csproj
```

Путь к Content не подключает игровые C#-типы. Для своих Entity создайте отдельный проект запуска редактора со ссылками на сборку игры и ProjectShockGLEditor. Пример точки входа:

```csharp
using ProjectShockGL;
using ProjectShockGL.UI;
using ProjectShockGLEditor;
using EngineGame = ProjectShockGL.Core.Game;

Settings.Initialize(isEditor: true);
UIActionCatalog.RegisterAssembly(typeof(DemoGame.Game).Assembly);
EngineGame.Initialize();
Editor.Initialize();
Application.Run();
```

Для Global UI actions из OxygenGL зарегистрируйте и её сборку. Регистрируется сборка, не каждый класс. Пересборка игровых типов требует перезапуска редактора: hot reload сборок нет.

<a id="architecture"></a>
## 3. Устройство и игровой цикл

| Система | Ответственность |
| --- | --- |
| Application | Окно, ввод, OpenGL и события загрузки, обновления, рендера, закрытия |
| Core.Game | World, UIManager, менеджер таймеров; обслуживание физики, UI и аудио |
| World | Владение объектами, создание, обновление, удаление, подготовка команд рендера |
| Object / Component | Поведение объекта и его состав |
| Content | Загрузка и кэш ресурсов |
| Renderer | Выполнение графических команд на GPU |
| OxygenGL.Core.Game | Необязательная организация игрока, уровней и сохранённой сессии |

Settings выбирает конфигурацию. Game.Initialize создаёт заданный класс и подписывает его на Application. Application.Run подготавливает окно и контекст, затем вызывает загрузку Game.

Порядок кадра:

1. Обновляются ввод и Time.
2. Game.Update обновляет World, таймеры и физику с игровым шагом; UI и обслуживание аудио используют независимый шаг.
3. Перед рендером синхронизируются CameraComponent, слушатель и зона реверберации.
4. Выполняются захваты камер наблюдения.
5. Мир рисуется с активной камеры с ResolutionScale и постобработкой.
6. Отдельно рисуются overlay/debug, UI и интерфейс редактора.

В Object.Update время уже масштабировано. Второе умножение на TimeScale изменит скорость повторно.

Редактор использует это же ядро без запуска игровых Start/Update/OnActiveChanged мира. Create и отрисовка нужны и редактору. IsDebug не превращает игру в редактор.

Исходники: [Application](../ProjectShockGL/Application.cs), [Game](../ProjectShockGL/Core/Game.cs), [World](../ProjectShockGL/World.cs).

<a id="lifecycle"></a>
## 4. Объекты, компоненты и жизненный цикл

### 4.1. Создание и поиск

Object принадлежит World. Компонент принадлежит Object и обслуживается через него. В игровом объекте:

```csharp
var spawned = World.Spawn<ProjectShockGL.Core.Object>();
spawned.Name = "TemporaryObject";
spawned.Transform.Position = new System.Numerics.Vector3(0, 1, 0);
World.Destroy(spawned);
```

World — свойство текущего объекта после принятия миром. У просто `new Object()` владельца ещё нет, обращение к World выбросит исключение. Для игрового создания используйте Spawn.

Find<T>() находит первый живой объект совместимого типа, включая наследников. Find("name") ищет точное имя, FindAll возвращает все совпадения. Для частого доступа сохраните ссылку; после уничтожения проверяйте IsDestroyed.

### 4.2. Назначение методов

| Метод | Когда и что делать |
| --- | --- |
| Create | При создании, также в редакторе. Добавить компоненты и локальные значения по умолчанию |
| OnActiveChanged | В игре при начальной инициализации активности и реальных изменениях |
| Start | Один раз при первом активном включении в игре; начать поведение после применения параметров |
| Update | Игровой шаг активного объекта; при TimeScale=0 может быть нулевым |
| Destroy | Отписки и освобождение принадлежащих объекту ресурсов |

После Create к объекту карты ещё применяются данные ассета и размещения: Transform, имя, свойства и Outputs. Не запускайте здесь движение двери, таймер прохождения или поиск ещё не загруженных соседей. Для этого подходит Start.

При первом включении сначала вызывается OnActiveChanged(true), затем Start. При следующих включениях Start не повторяется. Выключенный объект остаётся в World: его можно найти и включить SetActive(true). Выключенный Light не освещает сцену.

В переопределениях Start, Update и Destroy вызывайте base: базовый Object обслуживает компоненты и собственную очистку. Компоненты создаются через AddComponent<T>(), находятся через GetComponent<T>(). Игровую реакцию на IsActive редактор не вызывает.

### 4.3. Уничтожение и владение

World.Destroy запрашивает удаление; мир освобождает объект и исключает его из своих коллекций в порядке обработки. Уничтоженный экземпляр повторно не используется.

В Destroy отпишитесь от внешних событий, завершите свои таймеры и самостоятельные источники звука. Не вызывайте Dispose общей текстуры из Content при уничтожении одного объекта.

Cleanup — помощник для последовательности действий очистки. Сбой одного действия не мешает попытке выполнить остальные; ошибки могут объединяться и передаваться дальше. Это не замена правильному владению ресурсами и не подавление ошибок.

### 4.4. Статичность, Attach и KillY

Статичный объект всегда активен. После размещения в игре его Transform заблокирован, выключение и обычное удаление не выполняются. В редакторе он редактируется. Entity нельзя сделать статичной; Geometry всегда статична, у BrushBox подвижность задаётся Movable.

```csharp
if (World.Find("MovingBox") is { } box)
{
    AttachTo(box);
}
// Позже:
Detach();
```

Attach сохраняет мировую позицию и вращение, затем следует за позицией и вращением цели. Масштаб не наследуется. Есть Inputs AttachTo с именем цели и Detach без параметров. Объекты должны принадлежать одному World, циклы запрещены. Это не физическое соединение Rigidbody. Связь не записывается в .level: при необходимости её создаёт логика уровня.

У Entity ниже World.KillY вызывается Kill; по умолчанию он уничтожает объект. Kill можно переопределить. KillY настраивается для уровня в Environment.

Исходники: [Object](../ProjectShockGL/Core/Object.cs), [Component](../ProjectShockGL/Core/Component.cs), [Entity](../ProjectShockGL/Core/Entity.cs).

<a id="content"></a>
## 5. Content и настройки

### 5.1. Пути и загрузка

Settings.Initialize(false) читает только DefaultSettings.ini возле exe. Settings.Initialize(true) читает EditorSettings.ini возле exe и общий DefaultSettings.ini по [Settings] DefaultPath. Без DefaultPath общий файл ищется рядом с exe. Явная ссылка на отсутствующий файл вызывает ошибку. Для каждого ключа значение редактора имеет приоритет; отсутствующий ключ наследуется из общего файла, а пустая строка явно замещает базовую. GetInt/GetFloat/GetBool при пустой строке используют переданный в метод дефолт. Переданный флаг определяет Application.IsEditor; ключ IsEditor в INI не требуется. Старые GameSettings.ini и Layers.ini больше не читаются: перенесите параметры в DefaultSettings.ini, включая секцию [Layers].

Content выбирает непустой CustomPath, иначе Path. Settings.GetPath(section, key, defaultValue) вычисляет относительный путь от папки ini-файла, который предоставил значение. Так разрешаются Content Path/CustomPath, Window Icon и устаревший SavePath. Унаследованный путь считается от общего DefaultSettings.ini, переопределённый — от EditorSettings.ini; рабочая папка IDE не участвует. Имена ресурсов вроде StartupLevel и Audio Groups остаются именами внутри Content. SaveDirectory по-прежнему относится к LocalAppData/<имя игры>, если не задан абсолютным путём. В релизе обычно используются Path=Content и пустой CustomPath.

| Папка | Содержимое / пример |
| --- | --- |
| Models | OBJ: Content.LoadMesh("Props/Crate") |
| Textures | Content.LoadTexture("Props/Crate", TextureFormat.Png) |
| Atlases | PNG + JSON именованных областей для UI |
| Fonts | TTF: Content.LoadFont("NotoSans-Regular", 24) |
| Shaders | GLSL .vert / .frag: Content.LoadShaderProgram("Lit", "Lit") |
| Entities / Geometry / Details | JSON ассетов соответствующих объектов |
| Prefabs / Levels | JSON префабов / карты .level |
| UI / Particles | JSON дерева виджетов / настройки частиц |
| Audio | WAV и JSON групп |
| PostProcessProfiles / Lightmaps | Профили постобработки / результаты запекания |
| Localization | Таблицы переводов |

Имена обычно указываются от соответствующей папки без расширения. TextureFormat по умолчанию Jpeg, PNG указывайте явно. Соблюдайте регистр фактических файлов для переносимости. Часть загрузчиков возвращает null при отсутствии ресурса, часть выбрасывает исключение; ошибки записываются в Log.

### 5.2. Кэш и очистка

Повторный запрос обычно возвращает кэшированный экземпляр. Смена уровня очищает объекты World, но оставляет общие ресурсы Content. UnloadAll — полная очистка, не штатная выгрузка одного неиспользуемого ресурса.

| Ресурс | Кто завершает жизнь |
| --- | --- |
| LoadTexture / LoadMesh / LoadFont / LoadAudioClip | Content |
| Собственный RenderTexture или временный меш компонента | Создавший компонент |
| Audio.CreateSource | Вызывающий код через Dispose или общий Shutdown |
| Audio.PlayOneShot | Audio после окончания / Stop |
| Core.Timer | Создавший его код через Dispose |
| Widget / Canvas | Дерево UI через Destroy |

Правка файла не означает автоматического обновления кэша. Некоторые редакторские операции явно инвалидируют данные; для остальных ресурсов нужен перезапуск или предусмотренная перезагрузка.

### 5.3. Окно

Window/Mode: Windowed либо Borderless. Width/Height — размер окна; Borderless использует монитор. StartMaximized разворачивает обычное окно с заголовком. VSync включает синхронизацию кадров. Window/Icon — картинка иконки окна относительно папки приложения; иконка exe задаётся при сборке отдельно.

Rendering/ResolutionScale: 0.1–1. ResolutionFilter: Linear / Nearest. Меняется разрешение мира, UI остаётся полноразмерным. INI — исходная конфигурация; пользовательские изменения движок автоматически не сохраняет в отдельный файл.

Исходники: [Content](../ProjectShockGL/Content.cs), [Settings](../ProjectShockGL/Settings.cs).

<a id="editor"></a>
## 6. Уровни и редактор

### 6.1. Первый уровень

1. Укажите путь к DefaultSettings.ini игры в [Settings] DefaultPath редактора; Content наследуется из него.
2. Создайте File → New, добавьте BrushBox для пола и стен, затем свет.
3. Для OxygenGL разместите PlayerStart. В собственной архитектуре появление игрока определяете вы.
4. Настройте Edit → Environment и сохраните Content/Levels/FirstRoom.level.
5. Загрузите LevelManager.Load("FirstRoom") либо задайте StartupLevel при использовании OxygenGL.

Карта — данные размещения и окружения, не сохранение прохождения. Она хранит Placeables, Details, папки, группы и привязку lightmap.

При закрытии редактор запоминает путь открытого сохранённого уровня и восстанавливает его при следующем запуске. Данные хранятся в LocalAppData/ProjectShockGL/Editor отдельно для каждой папки Content. Несохранённые изменения автоматически не записываются; если файл уровня удалён, он не открывается.

### Запуск текущего уровня в игре

Кнопка Play на верхней панели сохраняет текущий уровень и запускает уже собранную игру отдельным процессом. Для нового уровня открывается окно сохранения; Cancel или ошибка сохранения отменяют запуск. Уровень должен лежать внутри исходной папки Content/Levels. Игра получает его имя и путь к тому же Content, поэтому использует только что сохранённый файл и ресурсы проекта.

В EditorSettings.ini задайте путь к игровому exe:

```ini
[Play]
Executable=../../../../MyGame/bin/Debug/net8.0/MyGame.exe
```

Абсолютный путь используется как есть; относительный считается от EditorSettings.ini, который читает запущенный редактор (обычно файл в его bin/Debug/net8.0). Игра запускается с рабочей папкой своего exe, аргументами `--level "Rooms/TestRoom" --content "D:/Projects/MyGame/Content"`. Settings.Initialize в игровом процессе временно переопределяет Game/StartupLevel и Content/CustomPath; INI не переписывается. Уровень проходит обычную загрузку OxygenGL с созданием игрока и HUD. В редакторском режиме эти аргументы игнорируются. Без аргументов сохраняется обычный старт из настроек.

Play не выполняет сборку. После изменения C# соберите игру в Rider; при первом использовании этой функции игре также нужна пересборка с новой версией движка, понимающей аргументы запуска. Пока дочерняя игра работает, повторный Play отключён. Закройте её окно, чтобы снова запустить тест. Редактор продолжает работать отдельно; изменения игровых объектов в тестовом процессе не переносятся обратно. Закрытие редактора не завершает запущенную игру принудительно. Кнопки Stop и временной карты пока нет. Сохранения игры продолжают работать по обычным правилам самой игры.

CreateProject.ps1 подставляет путь к игровой сборке в конфигурацию нового проекта. Publish.ps1 настраивает Play на соседний exe игры в dist, учитывая имя Game/Name.

### 6.2. Окна и действия

| Область | Назначение |
| --- | --- |
| Scene | Список объектов и общие папки |
| Groups | Редакторская видимость наборов |
| Palette | Создание BrushBox, Entity, Geometry, Details и префабов, папки и поиск |
| Inspector | Transform, IsActive, свойства, слои, поверхности, кнопка Edit Outputs |
| Верхняя панель | Gizmo, Snap, Grid и Play; настройки камеры и выбор вида доступны в SceneView |
| Edit | Environment, Texture, редакторы UI/Entity/Particles/Audio Groups/Post Processing, Bake Lighting |

| Действие | Управление |
| --- | --- |
| Выбор / множественный | ЛКМ / Ctrl+ЛКМ в сцене или Scene |
| Перебор перекрытых объектов | Повторные щелчки почти в одной точке SceneView |
| Полёт камеры | ПКМ, мышь, WASD; Q/E вниз/вверх |
| Сдвиг / фокус | Средняя кнопка мыши / F |
| Move / Rotate / Scale / Resize BrushBox | G / R / T / B |
| Временный Snap / отмена перетаскивания | Shift / Esc |
| Дублирование / удаление | Ctrl+D / Delete |
| Undo / Redo | Ctrl+Z / Ctrl+Y |
| Save / Save As | Ctrl+S / Ctrl+Shift+S |

Двойной щелчок числового поля включает ввод вместо перетаскивания. Общий gizmo нескольких объектов поддерживается; множественного изменения свойств Inspector нет.

Alt + G сбрасывает Position выделенных объектов в (0, 0, 0), Alt + R — Rotation в нулевой поворот, Alt + T — Scale в (1, 1, 1). Размер Size у BrushBox при этом не меняется. Alt + B отдельно сбрасывает Size выделенных BrushBox в (1, 1, 1), не затрагивая их трансформ и другие типы объектов; вся операция отменяется одним шагом. Команды работают над SceneView, поддерживают смешанное выделение объектов и Details и отменяются одним шагом Undo/Redo; при вводе текста или перетаскивании не срабатывают.

При курсоре над SceneView клавиши [ и ] уменьшают и увеличивают Step сетки на 0.1. Диапазон остаётся 0.01..100; при вводе текста, перетаскивании и управлении камерой зажатой ПКМ эти хоткеи не срабатывают.

Resize одного BrushBox меняет Size и позицию, оставляя противоположную грань на месте; учитывает поворот и масштаб и отменяется одним шагом. Texture — отдельный режим выбора граней.

Ортографические Top / Front / Side меняют плоскость сетки и управление видом. При возврате Perspective восстанавливается свободная камера. Lit/Unlit и Environment влияют только на предпросмотр. Рамка выделения вращается с объектом и показывает скрытые части иначе; физический AABB — отдельные границы.

### 6.3. Организация сцены и история

Папки Scene группируют разные виды размещений, раскрываются, выделяют содержимое и принимают drag-and-drop. Нет вложенности и общего Transform.

У папок Scene рядом с именем есть галочка видимости содержимого только в редакторе. Она не меняет IsActive и не отключает объекты в игре. Скрытые объекты и Details не выбираются щелчком в SceneView, но остаются доступны в иерархии. Перенос в папку или из неё сразу обновляет видимость. Флажок сохраняется в .level и поддерживает Undo/Redo; у старых папок по умолчанию включён.

Окно Groups по умолчанию скрыто, освободившееся место занимает Scene. Его можно открыть через View → Groups для работы со старыми группами. Система групп сохранена: скрытие любой группы объекта скрывает его в редакторе, но не меняет IsActive и игровую физику. Состав и видимость записываются в карту, игровой рендер редакторскую скрытость игнорирует.

Undo/Redo охватывает трансформы, Inspector, Outputs, Environment, создание, удаление и дублирование. Новая/открытая карта начинает новую историю. Undo удаления создаёт новый экземпляр с прежним GUID, а не оживляет C#-ссылку на старый.

### 6.4. Загрузка в игре

```csharp
ProjectShockGL.LevelManager.Load("NextRoom", entryIndex: 2);
```

Загрузка синхронная: подготавливается новый World, затем заменяется содержимое игрового мира. Есть Loading / Loaded и Unloading / Unloaded. К Loaded объекты и параметры созданы, но обычный игровой Start ещё не выполнен обновлением World.

Не запускайте вложенную смену уровня из её событий: действует защита повторного входа. EntryIndex передаёт данные перехода; выбор PlayerStart по нему выполняет OxygenGL, не ядро.

<a id="geometry"></a>
## 7. Geometry, BrushBox и Details

| Тип | Назначение |
| --- | --- |
| Geometry | Статичная модель окружения с необязательным примитивным коллайдером |
| BrushBox | Коробка с размерами и настройками граней, может быть подвижной |
| DetailPlacement | Статичное декоративное размещение без Object, компонентов и коллайдера |

Пример Content/Geometry/Wall.json:

```json
{
  "Model": "Architecture/Wall",
  "Texture": "Architecture/Concrete",
  "Color": [1, 1, 1, 1],
  "ColliderType": "Box",
  "Size": [4, 3, 0.5],
  "Lit": true
}
```

Нужны соответствующие OBJ и текстура. Коллайдер — примитив, не точная форма модели. В GeometryData поле Size для Box передаётся как HalfExtents, то есть половина размера коллайдера; это отличается от полного Size у BrushBox. Geometry всегда статична, её Saveable нельзя включить.

У BrushBox Size задаёт форму, Transform.Scale — дополнительный масштаб, TextureScale — повторение текстуры. Movable разрешает подвижность; SimulatePhysics создаёт Rigidbody и делает браш подвижным.

В Edit → Texture выберите грань в сцене: задаются Texture, UV scale/offset, SurfaceMode и Fit. Fit подгоняет UV под грань, затем их можно смещать. Настройки записываются в карту и префабы. Редактирования вершин, выдавливания и CSG пока нет.

| SurfaceMode | Назначение |
| --- | --- |
| Opaque | Непрозрачно, альфа не создаёт отверстий |
| Cutout | Пиксели ниже AlphaCutoff отбрасываются; решётки и листва |
| Transparent | Полупрозрачное смешивание; стекло, с ограничениями сортировки |

BackfaceCulling=false у меша показывает обратную сторону; Lit корректирует её нормаль. Это не добавляет толщину или двустороннюю физическую форму.

DetailAsset задаёт Mesh, Texture, TextureFormat, Color, Lit, BackfaceCulling. DetailPlacement хранит AssetPath, Id и трансформ; World.Details — отдельная коллекция. Загруженная игровая коллекция запечатывается для изменений. Details размещаются, трансформируются и редактируются в редакторе с Undo/Redo; кисти пока нет.

```json
{
  "Mesh": "Decoration/Grass",
  "Texture": "Decoration/Grass",
  "TextureFormat": "Png",
  "Color": [1, 1, 1, 1],
  "Lit": true,
  "BackfaceCulling": false
}
```

Это пример Content/Details/Grass.json. Совместимые размещения рисуются через instancing — один меш с набором трансформов. Статичные Geometry и BrushBox могут объединяться в батчи в игре с обычными Lit/Unlit; редактор сохраняет отдельную отрисовку. Разные текстуры, поверхности и пользовательские шейдеры ограничивают объединение. Общего пространственного отсечения этих наборов нет.

<a id="logic"></a>
## 8. Сущности, Inputs и Outputs

### 8.1. Объявление поведения

Entity — Object с параметрами и Outputs. Editable отмечает публичное свойство для Inspector и сохранения размещения. Input отмечает вызываемый метод, OutputEvent сообщает редактору имена событий, но не вызывает их.

Тип в сборке DemoGame:

```csharp
using ProjectShockGL;
using ProjectShockGL.Core;

namespace DemoGame;

[OutputEvent("Activated")]
public class Relay : Entity
{
    [Editable]
    public string Message { get; set; } = "Activated";

    [Input("Activate")]
    public void Activate()
    {
        Log.Print(Message);
        InvokeEvent("Activated");
    }
}
```

Для появления в Palette нужен JSON ассета с Class и доступная редактору сборка. Одного C#-класса недостаточно.

### 8.2. Связь уровня

Output хранит Event, TargetName, Input и Parameter. Отдельное окно Outputs открывается кнопкой Edit Outputs в Inspector или через Edit → Outputs и работает с одной выбранной Entity. В нём выбираются Event с учётом базовых классов, Target с поиском и Input цели; ручной ввод остаётся. Изменения используют общую историю Undo/Redo и сохраняются вместе с уровнем, отдельного Save нет. При смене выделения или закрытии окна текущая правка завершается; без одной выбранной сущности отображается подсказка.

Назовите Light `room_light`, выключите IsActive и у Relay добавьте:

| Event | Target | Input | Parameter |
| --- | --- | --- | --- |
| Activated | room_light | SetActive | true |

Activate у Relay включает свет. Если несколько живых объектов имеют одно имя, событие обращается к найденным целям с этим именем; для однозначной связи используйте уникальные имена.

Статические параметры разделяются запятыми и преобразуются с InvariantCulture: дробное число пишется через точку. Это не универсальная сериализация: Color, Vector3 и сложные структуры через Convert.ChangeType не поддерживаются; строка с запятой не является непрозрачным единым аргументом.

InvokeEvent("ValueChanged", value) может передать динамическое значение Input с одним совместимым параметром. Метод без параметров вызывается без него; при несовместимости используется обычный Parameter. Значение само по себе не превращается в ссылку на Object.

### 8.3. Ссылки по имени

```csharp
[ProjectShockGL.Core.Editable]
[ProjectShockGL.Core.ObjectName]
public string Target { get; set; } = "";
```

Такое строковое свойство получает выбор объекта из сцены и участвует в переназначении внутренних связей при копировании. Обычные строки движок не должен угадывать как ссылки.

Исходники: [Entity](../ProjectShockGL/Core/Entity.cs), [InputInvoker](../ProjectShockGL/InputInvoker.cs), [ObjectLinks](../ProjectShockGL/Core/ObjectLinks.cs).

<a id="assets"></a>
## 9. Ассеты, GUID и префабы

### 9.1. Ассет Entity

Content/Entities/Logic/Relay.json:

```json
{
  "Class": "DemoGame.Relay, DemoGame",
  "Parameters": {
    "Message": "Door control activated",
    "DebugBillboard": "Editor/Entity"
  }
}
```

Entity Asset Editor редактирует Class и параметры ключ–значение. Кнопка Choose рядом с Class открывает поиск по имени класса, пространству имён и сборке среди публичных конкретных Entity из загруженных сборок. Выбор заполняет Namespace.Class, Assembly; ручной ввод сохраняется. Список обновляется при открытии выбора, без создания экземпляров. Новые игровые классы требуют пересборки и перезапуска редактора. При первом Save назначается AssetId; повторный Save сохраняет его. Save As создаёт новый ассет с новым AssetId.

Параметры ассета — начальные значения. Свойства размещения в карте могут их переопределять. Редактирование ассета не является живой связью со всеми ранее созданными экземплярами.

Prop — сущность с моделью и автоматически подобранным примитивным коллайдером. В Parameters ассета задайте:

```json
{
  "Mesh": "Props/Crate",
  "Texture": "Props/Crate",
  "CollisionType": "Box"
}
```

CollisionType: None (также при отсутствии параметра), Box, Sphere или Capsule. Центр и размеры вычисляются по локальным BoundsMin/BoundsMax меша; поворот и масштаб учитываются самим коллайдером. Box точно охватывает локальную рамку. Sphere и вертикальная Capsule консервативно охватывают всю рамку, поэтому могут быть шире модели. При отсутствии модели коллайдер не создаётся. После создания коллайдера Prop добавляет Rigidbody, поэтому в Inspector доступны Simulate physics и Mass. Повторная загрузка сохраняет существующий Rigidbody и его настройки; при None или отсутствии модели компонент удаляется.

Для шейдера Prop добавьте в Parameters поля VertexShader, FragmentShader и ShaderParameters:

```json
{
  "Mesh": "Props/Crate",
  "Texture": "Props/Crate",
  "CollisionType": "Box",
  "VertexShader": "Lit",
  "FragmentShader": "LitFresnelPulse",
  "ShaderParameters": {
    "uFresnelColor": [1.0, 0.97, 0.91],
    "uFresnelStrength": 0.5,
    "uFresnelPower": 2.5
  }
}
```

Имена шейдеров задаются относительно Content/Shaders без расширений; файл LitFresnelPulse.frag должен быть в Content проекта. Если указана только одна стадия, другая использует Lit. Без этих полей Prop использует обычный Lit. ShaderParameters — JSON-объект (в Entity Asset Editor выберите тип Json для этой строки). Числа, bool, векторы и матрицы преобразуются по типу uniform; движковые параметры вроде uTime и uModel задавать нельзя. Неактивные/неизвестные uniform пропускаются. Параметры экземпляров независимы; повторный Load заменяет предыдущую настройку шейдера.

Lever (ProjectOxygenGL.Placeables.Lever) использует отдельный объект Handle по имени. В Start ручка прикрепляется к рычагу и размещается по локальному Offset без наследования масштаба. Origin модели ручки должен находиться в шарнире. У ручки не должно быть включённого Rigidbody; статичный объект прикрепить нельзя.

В Inspector задаются Axis (локальная ось, по умолчанию X), ActivatedAngle / DeactivatedAngle (градусы), Speed (коэффициент плавного приближения), AngleTolerance (допуск в градусах), ActivatedOnStart и унаследованный OnlyOnce. Для взаимодействия включите IsInteractable. Начальное положение применяется без событий. При включении сразу вызывается OnPreActivated, после завершения движения — OnActivated; при выключении сразу вызывается OnDeactivated. Событие OnClick также доступно. OnlyOnce выключает взаимодействие после включения, но не после первого выключения из начального включённого состояния. Повторный SetActivated с тем же состоянием ничего не вызывает.

### 9.2. Идентификаторы

Object.Guid — идентификатор экземпляра, используется картой и сохранением прохождения. EntityData.AssetId — идентификатор файла-шаблона, позволяет найти его после переноса по папкам.

Дублирование и вставка префаба дают новые Object.Guid; Undo удаления возвращает прежний. Не копируйте идентификатор между разными объектами.

Перед переносом старых ассетов выполните Entity Asset Editor → Fix Asset References. Он назначает недостающие AssetId, обновляет ссылки в картах/префабах, делает резервные копии и отчёт. Ошибки проверки запрещают запись. После переноса проверьте открытие уровней. Копия ассета с новым назначением не должна сохранять чужой AssetId — используйте Save As.

GUID-ссылки не распространяются автоматически на все ресурсы. Перенос текстуры или OBJ с путём-именем может потребовать исправить ссылки.

### 9.3. Префабы

Префаб — снимок одного или нескольких Placeable. Сохраните выделение через Save prefab и создайте экземпляр через Palette или код внутри объекта:

```csharp
var objects = ProjectShockGL.Core.Prefab.InstantiateAll("Puzzles/DoorAssembly",
    world: World,
    position: new System.Numerics.Vector3(4, 0, 8));
```

Instantiate предназначен для одного объекта, InstantiateAll — для набора. Вставка использует общую точку, без родительского Object. Изменение файла не обновляет уже размещённые экземпляры.

При вставке/дублировании набора выдаются новые имена и переназначаются внутренние Outputs и ObjectName-поля. Внешние ссылки остаются. Одинаковые непустые имена внутри набора проверяются до создания: такие связи неоднозначны. Произвольные строки не переназначаются.

<a id="time"></a>
## 10. Время, ввод и корутины

### 10.1. Время и ввод

| Time | Значение |
| --- | --- |
| DeltaSeconds / ElapsedTime | Игровой шаг / накопленное игровое время |
| UnscaledDeltaSeconds / UnscaledElapsedTime | Независимый шаг / накопленное время |
| TimeScale | Конечный неотрицательный множитель; 0 останавливает игровой отсчёт |

Object.Update получает масштабированный шаг. Пауза времени не запрещает Input и произвольные методы: блокировку управления задаёт игра.

Input использует Key, MouseButton и CursorMode из Silk.NET.Input. IsKey — удержание; IsKeyDown / IsKeyUp — переходы кадра. Для мыши есть соответствующие методы. При переходе к показу курсор центрируется в окне. Текстового InputField и игровой консоли пока нет.

ProjectShockGL.Tools.Random.Range предоставляет общий генератор: int имеет исключительную верхнюю границу. Rendering.Color хранит нормализованные компоненты; есть FromDrawing и готовые цвета с тонами.

### 10.2. Таймер

Timer не является Object. Его обновляет TimerManager из Game, а освобождает владелец:

```csharp
var timer = new ProjectShockGL.Core.Timer(useUnscaledTime: true);
timer.Finished += () => ProjectShockGL.Log.Print("Time elapsed");
timer.Run(2);
// Сохраните timer у владельца и вызовите Dispose при его уничтожении.
```

ValueChanged передаёт остаток, RemainingSeconds читает его. SetRemainingSeconds меняет остаток, SetPaused приостанавливает, Stop останавливает. Повторный Run перезапускает отсчёт без повторных подписок. Пауза не означает завершение.

### 10.3. Корутины

Корутина — IEnumerator, продолжаемый обновлением движка; это не отдельный поток. Методы внутри игрового Object/Entity:

```csharp
private System.Collections.IEnumerator Sequence()
{
    yield return new ProjectShockGL.Core.WaitForSeconds(1);
    ProjectShockGL.Log.Print("One game second elapsed");
    yield return new ProjectShockGL.Core.WaitForSeconds(1, useUnscaledTime: true);
    ProjectShockGL.Log.Print("One unscaled second elapsed");
}

public override void Start()
{
    base.Start();
    StartCoroutine(Sequence());
}
```

Yield null продолжает в следующем кадре; поддерживаются вложенные IEnumerator и предусмотренные ожидания. Неизвестный yield не становится произвольным async-await. StartCoroutine возвращает Coroutine; есть StopCoroutine и StopAllCoroutines.

Выключение владельца приостанавливает его корутины, уничтожение завершает. Для плавного изменения значения используйте шаги с Time.DeltaSeconds; готовой tween-системы пока нет.

<a id="physics"></a>
## 11. Физика

### 11.1. Формы и тела

Collider задаёт форму для запросов/контактов. Rigidbody добавляет динамическую симуляцию Bepu. Поддерживаются BoxCollider, SphereCollider, CapsuleCollider; произвольного compound-набора форм на одном объекте нет.

В Create сущности:

```csharp
var collider = AddComponent<ProjectShockGL.Core.BoxCollider>();
collider.HalfExtents = new System.Numerics.Vector3(0.5f);
var body = AddComponent<ProjectShockGL.Core.Rigidbody>();
body.Mass = 2;
```

LinearVelocity управляет линейной скоростью, AngularVelocity — угловой в радианах в секунду. AddImpulse(impulse) прикладывает импульс к центру масс, AddImpulse(impulse, worldPoint) может добавить вращение. Одинаковый импульс сильнее меняет скорость лёгкого тела.

Изменение Transform телепортирует тело, но не обязано обнулять скорости; при необходимости присвойте обеим Vector3.Zero. Отключённый Rigidbody оставляет коллайдер твёрдой опорой. У Entity Simulate physics отображается при наличии Rigidbody; у BrushBox флаг создаёт его.

### 11.2. Слои и запросы

Layer — бит слоя, CollidesWith — маска, не индекс строки в секции [Layers]:

```csharp
CollidesWith = ProjectShockGL.Layers.Get("Default")
             | ProjectShockGL.Layers.Get("Player");
```

В Inspector Layer выбирается списком, CollidesWith — галочками. Данные карты применяются после Create и могут переопределить его настройки. Секция [Layers] находится в DefaultSettings.ini. Редактор наследует её через DefaultPath; номера слоёв менять после создания карт нельзя без переноса сохранённых масок.

Запрос внутри объекта:

```csharp
var filter = new ProjectShockGL.PhysicsQueryFilter
{
    IgnoreObject = this,
    IgnoreTriggers = true
};
if (ProjectShockGL.Physics.Raycast(Transform.Position, Transform.Forward,
        4, ProjectShockGL.Layers.Everything, out var hit, filter))
{
    ProjectShockGL.Log.Print("Hit: " + hit.Object.Name);
}
```

Есть OverlapSphere, OverlapSphereAll, OverlapCapsule. Фильтр запроса не меняет CollidesWith. Дерево Bepu отбирает контактные пары, но текущие Raycast и Overlap перебирают коллайдеры. Собственные проверки и Bepu не являются одним алгоритмом для всех задач; некоторые коробочные проверки используют осевые границы, не точный повёрнутый или треугольный меш.

### 11.3. Триггеры и персонаж

IsTrigger задаёт область уведомлений вместо обычного твёрдого препятствия. Есть Object.OnTriggerEnter / Stay / Exit и OnCollisionEnter / Exit. Stay не принимает delta: используйте Time.DeltaSeconds для непрерывного действия.

CharacterController наследует капсульный коллайдер. Move принимает перемещение за шаг, не скорость. Пример внутри Update объекта с контроллером:

```csharp
var controller = GetComponent<ProjectShockGL.Core.CharacterController>();
controller?.Move(Transform.Forward * 2 * deltaSeconds);
```

Он решает скольжение, ступени, предел наклона и вытеснение пересекающимся движущимся коллайдером. Скорость, прыжок и гравитацию задаёт персонаж. Move обновляет IsGrounded и CollisionFlags.

Это не Rigidbody: автоматического толкания тел массой персонажа нет. Перенос движущимися платформами и полноценное решение зажатия не реализованы. Добавление Rigidbody к контроллеру само по себе не согласует две системы движения.

<a id="cameras"></a>
## 12. Камеры и мониторы

Application создаёт запасную Camera.Default. Camera.Active определяет основной вид. Transform.Forward направлен по локальной -Z; учитывайте это при подготовке моделей и точек появления.

CameraComponent владеет своей Camera, LocalPosition/LocalRotation задают смещение. Создайте компонент в Create, переключите его в игровой логике:

```csharp
var camera = AddComponent<ProjectShockGL.Core.CameraComponent>();
camera.LocalPosition = new System.Numerics.Vector3(0, 1.6f, 0);
// Сохраните camera в поле; в Start вызовите camera.MakeActive().
```

Отключение или уничтожение активной компонентной камеры возвращает запасную. В редакторе MakeActive не переключает рабочий вид. Автоматическая синхронизация выполняется перед рендером. Для направления фонарика внутри игрового шага можно явно вызвать Synchronize.

В Palette есть CameraEntity с Inputs MakeActive / ReleaseActive и CameraCaptureEntity с Width / Height / Filter. Захват рисует мир в RenderTexture без смены Camera.Active и слушателя аудио. UI основной игры туда не входит. Каждая камера добавляет проход мира.

Monitor — односторонний непрозрачный Unlit-квад без коллайдера. Он выводит RGB захвата как сплошной экран и принудительно использует Opaque, включая старые карты с сохранённым Cutout/Transparent. CameraName — имя CameraCapture на уровне; Setup меняет подключение кодом или Input. Transform.Scale задаёт размер поверхности независимо от разрешения захвата. Лицевая сторона монитора направлена по локальной +Z. Без камеры экран чёрный; отключённый захват оставляет последний кадр.

Для собственного экрана создайте RenderTexture через Content.CreateRenderTexture, вызовите Capture с отдельной камерой и используйте Texture. Ресурс принадлежит создателю и требует Dispose; компонент захвата освобождает свой автоматически.

<a id="render"></a>
## 13. Рендер и шейдеры

C# формирует команды и буферы, OpenGL передаёт отрисовку GPU. Draw call — отдельная команда отрисовки геометрии; батчинг уменьшает их число, объединяя совместимые объекты. MeshComponent создаёт MeshCommand, RenderQueue сортирует по RenderOrder и типу поверхности. Прозрачные объекты проверяют глубину, но не записывают её.

MeshComponent хранит Mesh, Texture, Color, Lit, Shader и ShaderParameters. Отдельной системы Material-ассетов нет. OBJ содержит геометрию, UV и нормали, не поведение сущности. ObjLoader преобразует V через 1-V; не переворачивайте текстуру второй раз специально для этого загрузчика.

### 13.1. Шейдер объекта

Внутри объекта с MeshComponent:

```csharp
var mesh = GetComponent<ProjectShockGL.Core.MeshComponent>();
if (mesh != null)
{
    mesh.Shader = ProjectShockGL.Content.LoadShaderProgram("Lit", "SimplePBR");
    mesh.ShaderParameters.Set("uRoughness", 0.7f);
    mesh.ShaderParameters.Set("uMetallic", 0.2f);
}
```

Uniform должны совпадать с GLSL. SimplePBR использует текущее освещение, но не отражения окружения и не полный PBR-пайплайн. Для деформаций есть Deform.vert; изменение формы требует согласованного преобразования нормалей.

Рендерер передаёт матрицы, цвет, текстуру, свет и туман при наличии соответствующих uniform. uTime — Time.ElapsedTime, uUnscaledTime — Time.UnscaledElapsedTime. Lit не добавляется к произвольной программе автоматически.

Для собственного свечения сохраните Shaders/Highlight.frag, начиная строго с первой строки:

```glsl
// @lit
uniform vec3 uGlowColor;
uniform float uGlowStrength;
vec3 GetEmission(vec3 normal, vec3 viewDirection)
{
    float rim = pow(1.0 - max(dot(normal, viewDirection), 0.0), 3.0);
    return uGlowColor * uGlowStrength * rim;
}
```

Content.LoadShaderProgram("Lit", "Highlight") вставит функцию в маркер стандартного Lit.frag и скомпилирует единую программу. Это не два прохода и не Shader Graph. Параметры задаются через ShaderParameters, свечение не освещает соседние объекты.

### 13.2. Постобработка

Edit → Post Processing Editor открывает редактор профилей. При первом открытии подхватывается профиль из Game/PostProcessingProfile, если файл существует. New создаёт профиль в режиме Effects; Open читает JSON из Content/PostProcessProfiles; Save перезаписывает текущий файл (для нового сначала выбирается путь); Save As сохраняет копию и переключает дальнейшую работу на неё. После сохранения обновляется кэш Content, поэтому следующий Apply загружает актуальные данные.

Каждый эффект находится в отдельном сворачиваемом разделе с Enabled и параметрами. Live preview in SceneView временно применяет профиль к текущей сцене и обновляется при изменении настроек; выключение предпросмотра или закрытие окна восстанавливает прежние активные настройки, включая шейдерные параметры. Сохранение меняет JSON, а не назначение профиля в настройках игры. При закрытии окна, New, Open или выходе из редактора изменённый профиль предлагает Save / Discard / Cancel. Discard возвращает последнее сохранённое состояние документа.

Старые профили открываются в режиме Shader: доступны имена шейдеров и Parameters JSON без автоматического преобразования. Переключение Mode в Effects использует типизированные настройки; прежние имена и Parameters остаются в профиле. Неверный JSON параметров показывается как ошибка и не сохраняется.

PostProcessSettings — статичное активное состояние. Профили лежат в Content/PostProcessProfiles. Mode выбирает способ обработки: Shader (0, по умолчанию для старых файлов) использует VertexShader, FragmentShader и Parameters; Effects (1) использует стандартный PostProcess.vert и PostProcessEffects.frag с типизированными настройками Effects. В JSON допустимы как числа, так и строки "Shader" / "Effects". В режиме Effects поля шейдеров и Parameters не используются.

```json
{
  "Mode": "Effects",
  "Enabled": true,
  "Effects": {
    "ColorAdjustment": { "Enabled": true, "Exposure": 0, "Contrast": 1, "Saturation": 0.7 },
    "Vignette": { "Enabled": true, "Intensity": 0.4, "Radius": 0.3, "Softness": 0.5 }
  }
}
```

Такой профиль можно сохранить, например, как Content/PostProcessProfiles/Menu.json и применить через PostProcessSettings.Apply("Menu"). Создание и изменение из кода:

```csharp
PostProcessSettings.Apply(new PostProcessProfile { Mode = PostProcessMode.Effects });
var effects = PostProcessSettings.Effects;
effects.Vignette.Enabled = true;
effects.Vignette.Intensity = 0.4f;
effects.ColorAdjustment.Enabled = true;
effects.ColorAdjustment.Saturation = 0.7f;
```

ColorAdjustment, Vignette, Grain, ChromaticAberration и LiftGammaGain выполняются в одном проходе. У каждого эффекта отдельный Enabled; отключённые эффекты не меняют изображение. Bloom выделяет яркие участки мира, уменьшает их и размывает в промежуточных текстурах RGBA16F, затем добавляет свечение перед цветокоррекцией.

Для Radius 0..2 сохраняется полное разрешение, чтобы не менять узкое свечение. При большем Radius выделение начинается с половинного размера; широкий ореол использует последовательные уменьшения до 1/4, 1/8 или 1/16. Радиус остаётся в пикселях исходной текстуры мира, с компенсацией размытия от уменьшения и обратного масштабирования. Порог применяется до усреднения; площадная фильтрация сохраняет вклад мелких источников и учитывает нечётные размеры. Это приближение исходного полного Gaussian blur: возможны небольшие различия на границах ореола.

При отключении Bloom или Intensity = 0 дополнительные проходы пропускаются. При Radius = 0 остаётся выделение яркости без размытия. В остальных случаях выполняются выделение, нужные уменьшения и два прохода размытия, затем общий финальный проход. Например, Radius 20 использует половинный и четвертной размеры: четыре прохода Bloom и один финальный. Большее число draw calls здесь не означает большую стоимость — работа идёт по меньшему числу пикселей.

Уровни создаются по мере необходимости, сохраняются для повторного использования при изменении Radius и освобождаются при смене разрешения или вместе с PostProcessor. В существующий проект нужно скопировать PostProcessEffects.frag, BloomExtract.frag, BloomDownsample.frag и BloomBlur.frag из StarterContent/Shaders в Content/Shaders. Старый PostProcess.frag менять не требуется; после обновления шейдеров перезапустите приложение, чтобы сбросить их кэш.

Порядок обработки: ChromaticAberration → добавление Bloom → ColorAdjustment → LiftGammaGain → Vignette → Grain. Exposure — ступени экспозиции (0 нейтрально); Contrast и Saturation — множители (1 нейтрально). ColorFilter умножает RGB. Lift поднимает тёмные участки, Gamma корректирует средние тона, Gain умножает результат; нейтральные цвета — чёрный, белый, белый соответственно. Это коррекция текущего LDR-изображения, без HDR и отдельного tone mapping. Цвет Vignette задаёт цвет затемнения, его Intensity находится в диапазоне 0..1. Grain использует Intensity 0..1, Size в экранных пикселях и Speed в обновлениях в секунду (0 фиксирует рисунок); анимация использует масштабируемый uTime. ChromaticAberration.Intensity задаётся в пикселях текстуры мира, поэтому при ResolutionScale смещение на экране масштабируется вместе с изображением. Альфа-канал мира сохраняется.
Bloom работает в режиме Effects и использует Enabled, Threshold (порог яркости, по умолчанию 0.8), Intensity (сила добавления, 0..16) и Radius (радиус размытия в пикселях текстуры мира, 0..64). Порог проверяется по самому яркому RGB-каналу до цветокоррекции; цвет свечения сохраняется. Мир пока хранится в LDR 0..1: порог 1 и выше не выделяет ярких областей, для начала подойдут 0.7–0.8. Radius = 0 оставляет только добавление выделенных участков без ореола. При ResolutionScale радиус на экране масштабируется вместе с изображением мира. UI рисуется после Bloom и не создаёт свечения.

```csharp
var bloom = PostProcessSettings.Effects.Bloom;
bloom.Enabled = true;
bloom.Threshold = 0.7f;
bloom.Intensity = 0.8f;
bloom.Radius = 8;
```

Параметры снимком фиксируются перед отрисовкой мира: изменения во время текущего прохода становятся видны на следующем кадре. Apply копирует настройки; изменения активного Effects не меняют кэш Content и JSON. Повторный Apply заменяет активную копию, поэтому сохранённую ссылку effects после переключения профиля нужно получить заново. Reset выключает постобработку, возвращает режим Shader, очищает параметры и создаёт настройки эффектов по умолчанию. Цвета Effects сохраняются массивами [R, G, B, A]; для коррекции используются RGB. Перед передачей в GPU нечисловые значения заменяются безопасными, а значения ограничиваются рабочими диапазонами.

Старые профили без Mode и Effects продолжают использовать прежний шейдер и словарь Parameters. Стандартный старый PostProcess поддерживает виньетку, film grain и chromatic aberration; управление этим режимом через Parameters сохранено. Постобработка и ResolutionScale применяются к миру; UI и ImGui рисуются отдельно в полном разрешении.

Исходники: [Renderer](../ProjectShockGL/Rendering/Renderer.cs), [RenderQueue](../ProjectShockGL/Rendering/RenderQueue.cs), [шейдеры](../StarterContent/Shaders).

<a id="lighting"></a>
## 14. Освещение

Light имеет Type Point / Spot / Directional и Mode Realtime / Baked. Point ограничен радиусом, Spot — радиусом и внутренним/внешним углом. При выделении видны радиус, конус или направление. Выключенный Light исключается из текущего освещения.

Environment задаёт AmbientColor, туман и SkyColor. При SkyColorEnabled цвет очистки берётся из окружения, иначе — у активной камеры. DynamicAmbientColorEnabled / DynamicAmbientColor позволяют отдельно поднять свет подвижных объектов без проб.

### Запекание

1. Подготовьте статичные Geometry, BrushBox и Details.
2. Нужным источникам назначьте Baked.
3. В Edit → Bake Lighting выберите качество, атлас и GI, нажмите Bake.
4. Дождитесь успешного результата и сохраните карту. Clear снимает привязку результата.

Создаются отдельные UV lightmap, обычная развёртка остаётся. Рассчитываются прямой свет, перекрытие геометрией и диффузные отскоки с цветом поверхностей (BounceCount, по умолчанию 1). Результат записывается в Content/Lightmaps, ссылка — в .level. Отмена не заменяет предыдущий результат незавершённым.

Статичная Lit-поверхность использует lightmap вместо повторного Ambient и добавляет Realtime. Динамические объекты получают Ambient / DynamicAmbient и Realtime, не получают Baked напрямую и не используют Light Probes.

После изменения статичной геометрии, цвета поверхностей или Baked-света нужно перезапекание. Запечённый свет не исчезает от выключения лампы в игре. Если нужно менять освещение во время игры, учитывайте это при выборе режима.

Текущая развёртка и упаковка базовые, качество зависит от разрешения и выборок. Realtime-теней, Mixed и нескольких отскоков GI пока нет.

<a id="ui"></a>
## 15. UI

### 15.1. Canvas и Widget

Sealed UIManager создаёт один Canvas. Тип выбирается Game/UICanvasClass; без настройки используется обычный Canvas. Корневые виджеты принадлежат Canvas, дочерние — Widget.

```csharp
using System.Numerics;
using ProjectShockGL;
using ProjectShockGL.UI;

namespace DemoGame;

public class GameCanvas : Canvas
{
    protected override void OnCreate()
    {
        var label = Add<Text>();
        label.Name = "Status";
        label.Rect.Position = new Vector2(20, 20);
        label.Rect.Size = new Vector2(320, 60);
        label.Font = Content.LoadFont("NotoSans-Regular", 24);
        label.Content = "Доступ разрешён / Access granted";
    }
}
```

Настройка: UICanvasClass=DemoGame.GameCanvas, DemoGame. Ещё один экран — ещё один корневой Widget или UIAsset в том же Canvas, не второй UIManager.

RectTransform вычисляет положение:

```text
AbsolutePosition = ParentPosition + ParentSize × Anchor + Position − Size × Pivot
```

Начало координат — левый верхний угол, Y вниз. Anchor=(0.5,0.5) выбирает центр родителя, Pivot=(0.5,0.5) совмещает с ним центр виджета. FillCanvas заполняет весь Canvas, а не только родителя; Rect и ручки блокируются.

SortOrder задаёт визуальный порядок, при равенстве учитываются соседи. SetAsFirstSibling / SetAsLastSibling / SetSiblingIndex меняют порядок в одном родителе. Мышь обрабатывается в согласованном порядке. Иерархия виджетов не связана с Attach объектов мира.

### 15.2. Pointer и события

Pointer у UIManager определяет попадание, наведение, нажатие, отпускание и прокрутку. Widget предоставляет OnMouseEnter / Exit / Pressed / Released для переопределения. HitTestVisible задаёт участие в выборе; декоративная картинка не должна случайно закрывать кнопку.

Button.Click — UIEvent:

```csharp
var button = ProjectShockGL.Core.Game.Instance.UIManager.Canvas.Add<Button>();
button.Rect.Size = new System.Numerics.Vector2(200, 50);
button.Click.AddListener(ProjectShockGL.Application.Quit);
// Отписка тем же делегатом:
button.Click.RemoveListener(ProjectShockGL.Application.Quit);
```

Click вызывается при отпускании левой кнопки над кнопкой после её нажатия. Есть цвета состояний и центрированный Text. Отключение во время начавшегося Click не отменяет оставшиеся Actions, но уничтожение и закрытие экрана ограничивают продолжение.

UIEvent<T> также предоставляет AddListener / RemoveListener с аргументом. Для отписки от лямбды сохраните её делегат, а не создавайте новую внешне такую же лямбду.

### 15.3. Image, атлас и 9-slice

Image принимает обычную Texture или Region. Атлас — PNG и JSON с Regions: X / Y / Width / Height в пикселях от верхнего левого угла изображения. Скрипты экспорта: [Photoshop](../Tools/Photoshop/ExportUiAtlas.jsx), [Aseprite](../Tools/Aseprite/ExportUiAtlas.lua).

```csharp
var atlas = ProjectShockGL.Content.LoadTextureAtlas("UI/Panels")
    ?? throw new System.IO.FileNotFoundException("UI atlas is missing.");
var image = ProjectShockGL.Core.Game.Instance.UIManager.Canvas.Add<Image>();
image.Region = atlas.GetRegion("Panel");
image.Rect.Size = new System.Numerics.Vector2(400, 220);
image.DrawMode = ImageDrawMode.Sliced;
image.Border = new System.Numerics.Vector4(8, 8, 8, 8);
image.BorderScale = 1;
image.EdgeMode = ImageSliceMode.Tile;
image.CenterMode = ImageSliceMode.Stretch;
image.FillCenter = true;
```

Border — Left / Top / Right / Bottom в пикселях исходной области, не всего атласа и не доли 0..1. BorderScale задаёт экранную толщину. Углы сохраняются, полосы и центр растягиваются или повторяются. Filled Horizontal/Vertical/Radial нет.
Для повторения всей текстуры или выбранного региона атласа используйте `image.DrawMode = ImageDrawMode.Tiled` и `image.TileScale = 1`. Размер плитки равен размеру текстуры или региона в пикселях, умноженному на TileScale; значение 2 делает плитку вдвое крупнее. Крайние плитки обрезаются по Rect, обрезка родителем также сохраняется. В UI Editor доступны Tiled и Tile scale; настройки сохраняются в JSON. При экстремально мелких плитках (больше 16384 на Image) используется одна растянутая область, чтобы ограничить число отрисовок.

### 15.4. Текст

Text использует Font из TTF и растрового атласа заданной высоты. Есть русский/английский, перенос, выравнивание, обрезка и измерение. Размер задаётся загруженным Font, не произвольным FontSize виджета. Rich text, Bold/Italic и автоматический подбор размера пока отсутствуют.

Для локализации настройте Localization/Tables и Language, затем Text.Table, Key и Localize=true. LocalizationManager.SetLanguage обновляет подписанные тексты. Предпросмотр редактора пока не переводит их автоматически. Формат таблиц: [LocalizationData](../ProjectShockGL/Localization/LocalizationData.cs).

TextScrollView содержит Body типа Text и прокрутку колесом. Text кэширует перенос и размещение символов; индекс строк позволяет двоичным поиском выбрать видимый диапазон без полного перебора документа при каждой прокрутке. Видимые символы одного Text объединяются в одну отрисовку с общей текстурой шрифта. Частично видимые символы обрезаются с корректировкой UV по Rect текста и области родителя; пустой или полностью скрытый текст не создаёт вызова отрисовки. CPU-буфер и GPU-меш переиспользуются, GPU-меш освобождается вместе с Renderer. При изменении текста, шрифта или ширины раскладка и индекс строятся заново. Это не общий ScrollView для произвольных дочерних Image/Widget; ползунка нет.

### Горизонтальная и вертикальная раскладка

HorizontalLayout и VerticalLayout — контейнеры для любых дочерних виджетов, в том числе других Layout. HorizontalLayout размещает детей слева направо, VerticalLayout — сверху вниз. Добавляются кодом или кнопками в Widgets UI Editor.

```csharp
var menu = canvas.Add<VerticalLayout>();
menu.Rect.Position = new Vector2(40, 60);
menu.Rect.Size = new Vector2(300, 240);
menu.Padding = new Vector4(12, 16, 12, 16); // Left, Top, Right, Bottom
menu.Spacing = 8;
menu.HorizontalAlignment = HorizontalAlignment.Center;
menu.VerticalAlignment = VerticalAlignment.Top;
menu.StretchChildren = true;

var first = menu.Add<Button>();
first.Rect.Size = new Vector2(100, 40);
var second = menu.Add<Button>();
second.Rect.Size = new Vector2(100, 40);
```

Здесь кнопки имеют высоту 40, ширину 276 и расстояние 8 между ними. StretchChildren растягивает только поперёк раскладки: ширину у VerticalLayout и высоту у HorizontalLayout. Выравнивание по этой оси при растягивании не влияет на положение. Без растягивания сохраняется собственный размер ребёнка; HorizontalAlignment и VerticalAlignment определяют выравнивание внутри доступного прямоугольника. При нехватке места содержимое продолжается вправо/вниз; Layout сам не обрезает его и не меняет свой размер.

Порядок раскладки соответствует порядку детей в иерархии и SetSiblingIndex. SortOrder меняет отрисовку и приоритет мыши, но не порядок раскладки. Невидимые дети не занимают место, выключенные IsEnabled продолжают занимать. FillCanvas сохраняет прежний смысл заполнения всего Canvas и исключает ребёнка из раскладки; обычно для элементов Layout этот флаг не нужен.

Раскладка вычисляется при обращении к Rect, поэтому отрисовка и проверка мыши используют одинаковые актуальные границы без ожидания следующего Update. Размеры, заданные вручную, хранятся отдельно от вычисленных: снятие StretchChildren возвращает исходный поперечный размер. После смены родителя обычные настройки Rect снова работают. Сохранение JSON записывает исходный Rect и настройки Layout, а не временно растянутые размеры.

В UI Editor у ребёнка Layout блокируются перемещение/resize мышью, Position, Anchor и Pivot. Size остаётся предпочитаемым размером: управляемая StretchChildren поперечная составляющая будет рассчитана родителем. Сами контейнеры редактируются как обычные виджеты, если их положение не управляется внешним Layout. Свойства Layout сохраняются в UI JSON и участвуют в существующем Undo/Redo. Автоматическое подстраивание контейнера под содержимое, гибкие веса и Grid пока не добавлены.

### 15.5. UI Editor и JSON

Для Text параметр Filter задаёт фильтрацию шрифта: FontFilter.Linear (по умолчанию) сглаживает текстуру символов, FontFilter.Nearest сохраняет резкие пиксельные края. В UI Editor список Filter находится рядом с Font size; значение сохраняется в JSON. Разные Text могут использовать общий Font с разной фильтрацией.

Edit → UI Editor: дерево слева, предпросмотр в центре, Inspector справа. В Widgets создаются элементы. В предпросмотре удерживайте ПКМ для перемещения, колесо масштабирует относительно курсора. Кнопка Fit в левом верхнем углу вписывает экран обратно. Выделение, перемещение и Resize учитывают текущий вид; размер ручек остаётся постоянным в пикселях. Масштаб и смещение не сохраняются в JSON и не входят в Undo/Redo. У выбранного виджета ручка A меняет Anchor относительно родителя, P — Pivot внутри виджета (диапазон 0..1). Ручки соединены линиями с соответствующими точками и разнесены, чтобы их можно было выбрать при совпадении. При перетаскивании Position компенсируется, поэтому положение виджета сохраняется; Undo/Redo возвращает изменение одним шагом, Esc отменяет его. У корня, FillCanvas и элементов, чьим Rect управляет родитель, ручки заблокированы. Поля Anchor/Pivot в Inspector остаются доступны по прежним правилам. Есть мышиное перемещение/resize, дублирование, удаление, смена порядка и родителя drag-and-drop, Undo/Redo. При смене родителя сохраняется положение на экране, циклы запрещены.

Корень UIAsset — экран: нулевые Position/Anchor/Pivot, размер следует Preview size и игровому Canvas. Его ручки заблокированы, вложенные панели редактируются. New / Open / Save работают с JSON отдельно от .level. Save перезаписывает открытый файл; для нового экрана окно выбора пути появляется только при первом сохранении. Save As сохраняет экран в выбранный файл и переключает редактор на эту копию; отмена диалога оставляет текущий файл прежним; закрытие самого окна изменённого экрана (крестиком или через Edit) предлагает Save / Discard / Cancel. Cancel оставляет экран открытым, Discard возвращает последнее сохранённое состояние. Редакторы сущностей, частиц, аудиогрупп, постобработки и UserSettings также проверяют изменения при закрытии своих окон.

```csharp
var canvas = ProjectShockGL.Core.Game.Instance.UIManager.Canvas;
var screen = ProjectShockGL.Content.LoadWidgetAsset("Screens/Menu").Instantiate(canvas);
var start = screen.Find<Button>("Start");
start?.Click.AddListener(() => ProjectShockGL.LevelManager.Load("FirstRoom"));
// Когда экран больше не нужен:
screen.Destroy();
```

Content.LoadWidgetAsset(name) загружает описание UIAsset, а Instantiate создаёт виджеты. Для сохранения используйте Content.SaveWidgetAsset(name, asset) либо перегрузку с корневым Widget. Имена задаются относительно Content/UI без расширения:

```csharp
var asset = ProjectShockGL.Content.LoadWidgetAsset("Screens/Menu");
ProjectShockGL.Content.SaveWidgetAsset("Screens/MenuCopy", asset);
```
Кодовая сборка и ассеты совместимы. Name и Find<T> ищут дочерние виджеты. Дополнительные публичные свойства с Editable появляются в UI Inspector и JSON для поддерживаемых сериализатором типов; штатные поля не дублируются.

### 15.6. Actions

У Button.Click можно добавить Action: Target — Widget данного экрана или Global, метод с UIAction и один параметр. Поддерживаются public void без аргумента либо с одним string / int / float / bool. Global-методы static; методы Widget вызываются на выбранном виджете.

```csharp
namespace DemoGame;

public static class MenuActions
{
    [ProjectShockGL.UI.UIAction("Load level")]
    public static void LoadLevel(string name)
    {
        ProjectShockGL.LevelManager.Load(name);
    }
}
```

Сборку зарегистрируйте через UIActionCatalog.RegisterAssembly в игре и редакторе. В JSON сохраняется идентификатор метода: переименование типа/метода или изменение сигнатуры может потребовать обновить ассет. Это не скриптовый язык и не доступ к любому методу игры.

Исходники: [UI](../ProjectShockGL/UI), [UIEditor](../ProjectShockGLEditor/UIEditor.cs).

<a id="particles"></a>
## 16. Частицы

ParticleSystemComponent хранит частицы внутри себя, не как отдельные Object. ParticleEmitter — Entity, загружающая JSON из Content/Particles; Inputs Play / Stop / Clear управляют эффектом.
StopAction: None (по умолчанию), Disable или Destroy. После исчезновения последней частицы завершённого воспроизведения Disable вызывает SetActive(false) у объекта-владельца, Destroy уничтожает весь объект вместе с компонентами. Burst завершается самостоятельно; Continuous — после Stop и исчезновения оставшихся частиц. Stop не удаляет владельца немедленно. Пустой Continuous с Rate = 0 остаётся воспроизводящимся, пока не вызван Stop. Действие выполняется один раз за воспроизведение; следующий Play запускает новый цикл. Clear очищает частицы и отменяет ожидающее действие завершения, не удаляя объект. В симуляции редактора завершающее действие не применяется; Particle Editor также принудительно оставляет None у предпросмотра, сохраняя выбранное значение в самом ассете. StopAction доступен в Particle Editor и сохраняется в JSON.

В Create объекта:

```csharp
var particles = AddComponent<ProjectShockGL.Core.ParticleSystemComponent>();
var asset = ProjectShockGL.Content.LoadParticle("Effects/Smoke")
    ?? throw new System.IO.FileNotFoundException("Particle asset is missing.");
particles.Apply(asset);
```

Shape Point / Box / Sphere / Cone задаёт рождение. Offset локальный; позиция и поворот владельца учитываются при рождении, масштаб не растягивает область автоматически. Родившиеся частицы движутся в мировом пространстве.
InitialDirection выбирает начальное направление: Direction сохраняет прежнее поведение Velocity (для Cone — случайное направление внутри конуса вдоль локального -Z); Outward направляет частицу от центра Shape к месту её рождения. Центр учитывает Offset, а скорость поворачивается вместе с эмиттером. Для Point или рождения точно в центре Outward выбирает случайное равномерное направление на сфере. У Cone точки рождения лежат на диске, поэтому Outward направлен радиально по этому диску; ConeAngle используется в Direction.

StartSpeed — необязательный ParticleRange с Min / Max. Без него скорость берётся из длины Velocity, поэтому старые JSON сохраняют прежнее поведение. При заданном диапазоне скорость выбирается один раз при рождении; Min = Max задаёт постоянное значение. Значения должны быть конечными, неотрицательными, Min <= Max. Direction с нулевым Velocity и заданным StartSpeed использует локальное -Z (у Cone сохраняется выбор направления в конусе). Изменение настроек влияет на следующие рождения, а не на уже живые частицы.

В Particle Editor раздел Initial velocity содержит Initial direction, Min speed и Max speed. Пока диапазон не задан, поля показывают длину Velocity; редактирование любого поля создаёт StartSpeed. Кнопка Use Velocity length возвращает прежний источник скорости. Настройки сохраняются в JSON, изменение перезапускает предпросмотр.

```csharp
particles.EmissionMode = ParticleEmissionMode.Burst;
particles.BurstCount = 40;
particles.Shape = ParticleShape.Sphere;
particles.InitialDirection = ParticleInitialDirection.Outward;
particles.StartSpeed = new ParticleRange(2, 5);
```

Continuous использует Rate и MaxParticles. Burst создаёт BurstCount при Play. Stop прекращает появление новых, живые продолжают существовать; Clear удаляет их. Для Burst повторный Play создаёт новый выброс.

Particle Editor предоставляет New / Open / Save / Save As, живой preview, Play / Pause / Restart. Play после Pause продолжает без нового Burst. Есть начальные диапазоны размера, времени жизни, поворота; скорость вращения, размер по кривой, цвет по градиенту, Velocity over Lifetime и Noise.

Alpha подходит для дыма с альфой, Additive — для свечения (чёрный не добавляет цвет), Multiply — для затемнения (белый нейтрален при соответствующей альфе).

Эмиттер рисуется одним Unlit-проходом с туманом. CPU симулирует и сортирует видимые частицы, GPU рисует квады. Вне поля зрения симуляция продолжается, но частицы не загружаются на GPU. Проверка учитывает текущий размер квадрата; нулевая альфа отбрасывается до расчёта тумана.

Большие перекрывающиеся прозрачные квады могут быть дорогими при одном draw call. Важны экранное покрытие, размер и число слоёв, а не только число частиц. Soft particles, столкновения частиц и GPU-симуляция пока не реализованы.

<a id="audio"></a>
## 17. Звук

### 17.1. Клип и воспроизведение

AudioClip — общие данные из Content/Audio. AudioSource — одно воспроизведение, AudioSourceComponent связывает его с Object и освобождает при уничтожении владельца.

WAV поддерживает mono/stereo PCM 8/16/24/32 и float32; старшие форматы преобразуются в PCM16. Клип целиком загружается в память, предел — 256 MiB PCM. Нет streaming, OGG/MP3 и многоканальных записей.

```csharp
using AudioSystem = ProjectShockGL.Audio.Audio;
using ProjectShockGL.Audio;

var clip = ProjectShockGL.Content.LoadAudioClip("Effects/Impact")
    ?? throw new System.IO.FileNotFoundException("Audio clip is missing.");
var shot = AudioSystem.PlayOneShot(clip,
    spatialMode: AudioSpatialMode.ThreeD,
    position: new System.Numerics.Vector3(2, 1, 0),
    volume: 0.8f,
    groupName: "Effects",
    reverbEnabled: true,
    minDistance: 1,
    maxDistance: 20);
```

PlayOneShot по умолчанию создаёт 2D без Loop. Pause сохраняет источник, Resume продолжает. Stop освобождает сразу, Stop(fadeOut) — после затухания; естественное окончание очищается на следующем Audio.Update по состоянию OpenAL. Клип остаётся в Content. Без устройства возвращается уже освобождённый источник; перед поздней командой проверяйте IsDisposed.

Для музыки используйте AudioSystem.CreateSource(clip), задайте Loop, Volume, ReverbEnabled и вызовите Play. Музыка в 2D уже работает, но длинный WAV целиком занимает память. Источник принадлежит вашему коду и требует Dispose. Чтобы он пережил уровень, не делайте его единственным владельцем уничтожаемую сущность этого уровня.

### 17.2. AudioEmitter и 3D

В Palette AudioEmitter предоставляет ClipName с выбором WAV, SpatialMode, Volume 0..1, Loop, PlayOnStart, GroupName, ReverbEnabled и расстояния. Inputs Play / Pause / Resume / Stop не принимают параметров. Без PlayOnStart источник ждёт Play, в редакторе автоматически не звучит.

TwoD не зависит от камеры. ThreeD следует мировой позиции владельца: до MinDistance громкость полная, затем линейно уходит в ноль к MaxDistance. У обычного компонента по умолчанию TwoD, у AudioEmitter — ThreeD. Для отдельного AudioSource задавайте Position самостоятельно. Требуется 0 < MinDistance < MaxDistance.

Stereo в 3D сводится в отдельный mono-буфер, исходный stereo остаётся для 2D. Для позиционных эффектов лучше исходный mono. Переключение режима сохраняет позицию воспроизведения и Pause.

Слушатель получает позицию и ориентацию Camera.Active после синхронизации, камеры наблюдения его не меняют. Fade In через Play(seconds) и Fade Out через Stop(seconds) используют unscaled-время. Отключение владельца/компонента приостанавливает его звук; вручную поставленный Pause при включении автоматически не снимается.

### 17.3. Группы громкости

В обоих INI настройте Audio/Groups=Mixer для Content/Audio/Mixer.json:

```json
{
  "Groups": [
    { "Name": "Master", "Volume": 1 },
    { "Name": "Music", "Parent": "Master", "Volume": 0.8 },
    { "Name": "Effects", "Parent": "Master", "Volume": 1 },
    { "Name": "Environment", "Parent": "Effects", "Volume": 0.6 }
  ]
}
```

Game.Load читает группы до уровня, в игре и редакторе одинаково. Без настройки остаётся Master с громкостью 1. Имена уникальны без учёта регистра, отсутствующие родители и циклы запрещены. Проверяется весь файл до применения.

Итог: Volume источника × Fade × Volume группы × Volume всех родителей. Пространственное ослабление применяется дополнительно. Пустое/неизвестное GroupName использует Master; неизвестное имя сохраняется, чтобы позже подключить зарегистрированную группу.

Edit → Audio Groups Editor редактирует JSON через New / Open / Save / Save As. Сохранение активного файла обновляет группы редактора. Другой Save As не становится активным автоматически; уже запущенная игра не следит за файлом на диске. Явная перезагрузка: AudioSystem.ApplyGroups(Content.LoadAudioGroups("Mixer")).

В игре AudioSystem.GetGroup("Music") возвращает группу для изменения Volume. Изменение не переписывает JSON, пользовательские настройки нужно сохранять отдельно. После замены конфигурации ссылки на удалённые группы получите заново. Кодовая регистрация CreateGroup также доступна.

У AudioGroup есть runtime-флаги Muted и Paused. Они наследуются всеми дочерними группами. Muted обнуляет итоговую громкость без изменения Volume, позиции записи и хода Fade. Paused приостанавливает воспроизведение и Fade; новый источник в этой ветке сразу ожидает снятия паузы. Muted/Paused — отдельные состояния, снятие одного не отменяет другое. В Mixer.json и Audio Groups Editor сейчас сохраняются определения групп, родители и Volume, а эти флаги задаются игровым кодом.

```csharp
using AudioSystem = ProjectShockGL.Audio.Audio;

var gameplay = AudioSystem.GetGroup("Gameplay");
if (gameplay != null)
{
    gameplay.Paused = true;
    // При продолжении:
    gameplay.Paused = false;
    // Независимое отключение звука категории:
    gameplay.Muted = true;
    gameplay.Muted = false;
}
```

Для выборочной игровой паузы сначала создайте Gameplay в Audio Groups Editor, поместите под неё игровые группы, а Interface оставьте отдельной веткой Master. Если Interface остаётся дочерней Effects, пауза Effects затронет и UI. Иерархия не меняется автоматически; TimeScale также не включает групповую паузу сам.

Ручной Source.Pause, групповая пауза и недоступность владельца/компонента учитываются независимо. Resume снимает только ручную причину; включение объекта — только его недоступность. Пока остаётся хотя бы одна причина, звук не продолжается. После Stop изменение группы не перезапускает звук. Приостановленный PlayOneShot сохраняется, приглушённый продолжает играть и может закончиться/очиститься в тишине. Смена GroupName, родителя или конфигурации сразу пересчитывает причины паузы. Уже возникший хвост общего EFX-эффекта может продолжать звучать: групповой Mute/Pause не является раздельным микшером хвостов реверберации.

### 17.4. Реверберация

AudioReverbZone имеет Box / Sphere, Priority, TransitionTime и Room / Hall / Cave / Custom. BoxSize — полный размер; коробка учитывает поворот и абсолютный масштаб. Сфера использует Radius и максимальную компоненту абсолютного масштаба. При выделении показывается каркас.

Preset копирует параметры. Ручное изменение Strength, DecayTime, DecayHFRatio, Density, Diffusion, GainHF переводит его в Custom. Изменение формы, трансформа и Priority не меняет пресет.

Выбор идёт по позиции слушателя в World. Побеждает наибольший Priority; при равенстве — первая созданная подходящая зона. Выключенные и уничтоженные зоны не участвуют. Переход плавный за TransitionTime на unscaled-времени; выход приглушает эффект и хвост за время последней зоны. Ноль означает мгновенную смену.

ReverbEnabled источника независим от 2D/3D, по умолчанию true. Для сухой музыки/UI выключите его. Используется один общий эффект OpenAL EFX, а не смешивание нескольких помещений. Стены и двери сами не рассчитывают акустику и не блокируют звук. Если EFX нет, обычный звук продолжает работать; доступность — Audio.IsReverbAvailable, причина — в Log.

<a id="saves"></a>
## 18. Сохранения и OxygenGL

### 18.1. Кто за что отвечает

| Часть | Ответственность |
| --- | --- |
| SaveManager | Слоты, данные в памяти, чтение/запись JSON, события Saving / Saved / Loaded |
| SaveHelper | Состояния объектов по GUID в рамках именованного уровня |
| Core.GameState | Пустая основа состояния игры |
| OxygenGL.Core.GameState | Уровень и Transform игрока |
| OxygenGL.Core.Game | Переходы, создание игрока, сбор и восстановление сессии |

SaveManager не загружает уровень. В своей архитектуре вы задаёте подписки и порядок; OxygenGL предоставляет готовую реализацию, но не обязательный контракт ядра.

### 18.2. Данные объекта

Entity по умолчанию Saveable=true, Object — false. Geometry запрещает сохранение своего игрового состояния. Player и Character OxygenGL исключены: их данные принадлежат сессии.

SaveHelper сохраняет Transform, IsActive, удаление и данные объекта через интерфейсы. Пример методов внутри класса с полем bool _opened:

```csharp
public override void OnCaptureState(ProjectShockGL.Core.IObjectStateWriter state)
{
    base.OnCaptureState(state);
    state.Set("Opened", _opened);
}

public override void OnRestoreState(ProjectShockGL.Core.IObjectStateReader state)
{
    base.OnRestoreState(state);
    _opened = state.Get("Opened", false);
}
```

Не сохраняйте живую C#-ссылку вместо идентификатора. Компоненты не сохраняют автоматически всё своё внутреннее состояние: скорости Rigidbody, прогресс механизма и другие необходимые данные нужно включить явно.

GUID объектов карты должны быть записаны в .level; старый уровень перед использованием сохранений пересохраните редактором. Динамические Saveable-объекты пересоздаются по происхождению: ассет, член префаба либо класс World.Spawn. Тип должен быть доступен и создаваться без параметров. Произвольные изменения после спавна без записи состояния не восстановятся автоматически.

### 18.3. Слоты

```csharp
var slotId = ProjectShockGL.SaveManager.CreateSlot();
ProjectShockGL.SaveManager.Save();
var slots = ProjectShockGL.SaveManager.GetSlots();
// Существующий слот:
ProjectShockGL.SaveManager.SelectSlot(slotId);
ProjectShockGL.SaveManager.Load();
```

CreateSlot выбирает идентификатор, файл появляется после успешного Save. GetSlots возвращает .save со временем записи. Save/Load не принимают путь: Game/SaveDirectory задаёт каталог. Относительный — от LocalAppData/<Game Name>, абсолютный используется напрямую. Смена Game/Name меняет путь относительных сохранений.

Saving приходит перед записью; Saved передаёт SaveResult, Loaded — LoadResult. Проверяйте результат. Сбор уровня в память не равен записи на диск.

### 18.4. Порядок OxygenGL

OxygenGL.Core.Game читает StartupLevel. После LevelManager.Loaded она восстанавливает SaveHelper, создаёт Player и Character, применяет Transform сохранённой сессии и вызывает BeginPlay. EntryIndex выбирает PlayerStart перехода; сохранение возвращает записанную позицию игрока. Start объектов выполняется после восстановления при обычном обновлении мира.

На Unloading и перед Save через Saving состояние уровня собирается в память; на диск — только по Save. EndPlay связан с уходом с уровня. Есть события и виртуальные OnBeginPlay / OnEndPlay для расширения Game.

Для использования OxygenGL унаследуйте свою Game от ProjectOxygenGL.Core.Game, а не от Core.Game ядра, и задайте StartupLevel. Game/PlayerClass и PlayerCharacterClass должны обозначать наследников OxygenGL.Core.Player и OxygenGL.Core.Character; без указанных классов они не создаются автоматически. GameStateClass обозначает наследника OxygenGL.Core.GameState, по умолчанию используется базовый тип OxygenGL. GameState можно наследовать, расширив OnCaptureState / OnRestoreState у Game. HUD и управление игроком — также соглашения OxygenGL, не обязательная часть Canvas.

Save Level State в Environment исключает уровень из сбора и восстановления — например, меню. Новую игру организует игровая архитектура: GetData().Levels.Clear() и GetData().SetGameState(null) очищают разные данные. Учитывайте, что последующее Unloading сохраняемой старой карты может снова собрать её состояние: порядок перехода и исключение меню нужно задать осознанно.

Исходники: [SaveManager](../ProjectShockGL/SaveManager.cs), [SaveHelper](../ProjectShockGL/SaveHelper.cs), [OxygenGL.Game](../ProjectOxygenGL/Core/Game.cs).

<a id="release"></a>
## 19. Отладка и публикация

### 19.1. Log и DebugRender

Log.Print / PrintWarning / PrintError пишут в консоль и LocalAppData/<Game Name>/Logs/Game.log либо Editor.log. Файл текущего запуска перезаписывается при инициализации. Ошибка записи файла не должна лишать вывода в консоль.

DebugRender объектов и компонентов работает в standalone при Application/IsDebug=true. DebugRenderSelected вызывается редактором для выделенного. DebugDraw предоставляет Line, Box, Sphere, Billboard. В расширении базового поведения вызывайте base-метод. Это отрисовка ядра, не зависимость от ImGui.

IsDebug=false исключает отладочный проход; режим редактора определяется отдельно. Обязательное изображение игры нельзя строить только на DebugRender.

### 19.2. Показатели

Игровой debug-overlay показывает FPS, время кадра, CPU Update/Render, draw calls мира/постобработки/UI-debug, треугольники, размеры мира и managed-память. В редакторе View → Statistics включает те же показатели в левом нижнем углу SceneView, включая время обновления аудио. Панель не перехватывает мышь, остаётся под окнами редактора и скрывается при открытии UI Editor или Particle Editor. Данные обновляются четыре раза в секунду; draw calls и треугольники относятся к рендереру движка и не включают внутреннюю отрисовку ImGui. Последняя не включает всю нативную и GPU-память.

Audio CPU включает обслуживание источников и Spatial-синхронизацию. Эти затраты уже входят в Update/Render; фоновое микширование OpenAL не измеряется. CPU Render — не полный замер GPU: драйвер может выполнять команды асинхронно.

Сравнивайте одинаковое положение камеры и состояние сцены без VSync. 300 FPS — около 3.33 мс кадра, 200 — 5 мс. Само количество draw calls ещё не описывает стоимость больших прозрачных частиц или дополнительных камер.

### 19.3. Проверки

Из корня репозитория:

```powershell
dotnet run --project tests/LifecycleChecks
dotnet run --project tests/PhysicsChecks
dotnet run --project tests/UIChecks
dotnet run --project tests/EditorChecks -- --imgui
dotnet run --project tests/AudioChecks
dotnet run --project tests/TextChecks -- . --render
```

Есть также проверки времени, корутин, камер, движения, ввода, постобработки и окна. Запускайте подходящие к изменению. Для сравнения Bloom запустите `dotnet run --project tests/BloomChecks/BloomChecks.csproj -- <корень движка>`. Тест сопоставляет текущую версию с сохранённой полноразмерной реализацией через GL_TIME_ELAPSED, проверяет изображение и сохраняет замеры и снимки в artifacts/BloomBenchmark. Измеряется GPU-время самого Bloom, а не FPS всей игры. GPU-проверкам нужен OpenGL; AudioChecks использует null-вывод и не воспроизводит сигналы через колонки. Они не заменяют тест игры, прослушивание и запуск релизной сборки на другом компьютере.

### 19.4. Выпуск

Публикация готовит запуск без IDE. Пример для собственного игрового проекта:

```powershell
dotnet publish .\DemoGame\DemoGame.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o .\publish-game
```

Редактор публикуется своим проектом/точкой входа в отдельную временную папку. Для общей поставки затем объедините приложения и один Content. В репозитории движка универсального Publish.ps1 нет; автоматизация комплекта относится к вашему игровому проекту.

SingleFile упаковывает подходящие зависимости; нативные библиотеки имеют отдельные правила доставки/извлечения. Контент не обязан быть внутри exe. DefaultSettings.ini, EditorSettings.ini и Content должны находиться в согласованной структуре. Сохраняйте сведения о лицензиях библиотек, включая OpenAL Soft.

Проверьте комплект без исходных каталогов и SDK: CustomPath пуст, Content внутри своей папки, оба exe работают, уровни и сохранения загружаются после перезапуска. OutputType=WinExe убирает консоль игры; редактор может оставаться Exe с консолью. Ошибки игры без консоли ищите в Log.

<a id="sources"></a>
## 20. Карта исходников

| Система | Где читать дальше |
| --- | --- |
| Запуск и цикл | [Application](../ProjectShockGL/Application.cs), [Game](../ProjectShockGL/Core/Game.cs), [Time](../ProjectShockGL/Time.cs) |
| Объекты | [World](../ProjectShockGL/World.cs), [Object](../ProjectShockGL/Core/Object.cs), [Component](../ProjectShockGL/Core/Component.cs) |
| Ресурсы | [Content](../ProjectShockGL/Content.cs), [Settings](../ProjectShockGL/Settings.cs) |
| Редактор | [Editor](../ProjectShockGLEditor/Editor.cs), [Inspector](../ProjectShockGLEditor/Inspector.cs) |
| Логика | [Entity](../ProjectShockGL/Core/Entity.cs), [ObjectLinks](../ProjectShockGL/Core/ObjectLinks.cs) |
| Физика | [Physics](../ProjectShockGL/Physics.cs), [Rigidbody](../ProjectShockGL/Core/Rigidbody.cs), [CharacterController](../ProjectShockGL/Core/CharacterController.cs) |
| Рендер | [Renderer](../ProjectShockGL/Rendering/Renderer.cs), [RenderQueue](../ProjectShockGL/Rendering/RenderQueue.cs) |
| UI | [UIManager](../ProjectShockGL/UI/UIManager.cs), [Widget](../ProjectShockGL/UI/Widget.cs), [UIAsset](../ProjectShockGL/UI/UIAsset.cs) |
| Звук | [Audio](../ProjectShockGL/Audio/Audio.cs), [AudioSource](../ProjectShockGL/Audio/AudioSource.cs), [AudioReverbZone](../ProjectShockGL/Placeables/AudioReverbZone.cs) |
| Частицы | [ParticleSystemComponent](../ProjectShockGL/Core/ParticleSystemComponent.cs), [ParticleAsset](../ProjectShockGL/Core/ParticleAsset.cs) |
| Сохранения | [SaveManager](../ProjectShockGL/SaveManager.cs), [SaveHelper](../ProjectShockGL/SaveHelper.cs) |
| Игровая архитектура | [OxygenGL/Core](../ProjectOxygenGL/Core) |

### Пользовательские настройки

Описание профиля находится в `Content/<имя>.json`. Пример — `StarterContent/Default.json`:

```json
{
  "Options": [
    { "Name": "MasterVolume", "Type": "Float", "DefaultValue": 1.0 },
    { "Name": "Language", "Type": "String", "DefaultValue": "en" },
    { "Name": "Fullscreen", "Type": "Bool", "DefaultValue": false },
    { "Name": "Quality", "Type": "Int", "DefaultValue": 2 }
  ]
}
```

В `DefaultSettings.ini`, в секции `[Game]`, укажите:

```ini
UserSettingsDefaultProfile=Default
UserSettingsProfile=UserSettings
```

При указанном профиле Application загружает настройки после инициализации Content, до событий загрузки игры. Без указанного профиля существующие проекты запускаются как прежде. Можно вызвать `UserSettings.Initialize()` самостоятельно после инициализации Content; повторный вызов ничего не меняет.

Пользовательский файл находится в родительской папке настроенного каталога сохранений: при стандартном `SaveDirectory=Saves` это `LocalAppData/<Game/Name>/UserSettings.json`, рядом с папкой `Saves`. Для абсолютного SaveDirectory используется его родительская папка. UserSettingsDefaultProfile задаёт имя профиля дефолтов в Content. UserSettingsProfile задаёт имя пользовательского файла без пути и расширения; .json добавляется автоматически.

```csharp
var volume = UserSettings.Profile.Get("MasterVolume");
float current = volume.Get<float>();
volume.Set(0.7f);

UserSettings.ProfileChanged += changes =>
{
    if (changes.TryGetValue("MasterVolume", out var option))
    {
        // Игра самостоятельно применяет option.Get<float>().
    }
};

UserSettings.Save();
UserSettings.Reset(); // Сброс в памяти; для записи вызвать Save().
```

Поддерживаются int, float, string и bool. Имена чувствительны к регистру. Неверное имя, неверный тип в Get/Set и нечисловые float вызывают исключение. Неизменившееся значение не вызывает ProfileChanged. Reset отправляет одно уведомление со словарём действительно изменённых записей по имени. ProfileChanged передаёт IReadOnlyDictionary<string, UserSettingsOption>; нужную запись можно получить через TryGetValue без перебора. Save не вызывает ProfileChanged. Начальная загрузка не отправляет уведомление: при запуске игра читает готовый Profile и применяет его сама.

При отсутствии пользовательского файла используются дефолты. Новые параметры получают дефолты, неизвестные сохранённые параметры игнорируются, несовместимые значения заменяются дефолтами с предупреждением в логе. Повреждённый пользовательский файл оставляет профиль на дефолтах; запись происходит только по Save. Ошибки самого описания профиля сообщаются при загрузке. Save записывает через временный файл и сообщает о невозможности записи исключением.

Движок не применяет настройки к окну, аудио или локализации автоматически. Редактор дефолтных профилей находится в Edit → UserSettings Editor. Таблица содержит Name, Type и Default Value; Add Setting добавляет строку, Delete удаляет её. При изменении типа дефолт сбрасывается в 0, пустую строку или false. New создаёт пустой профиль, Open открывает JSON из Content, Save сохраняет текущий файл, Save As сохраняет копию и переключается на неё. Несохранённые изменения требуют Save / Discard / Cancel при закрытии, New или Open. Пользовательский файл рядом с Saves это окно не открывает и не изменяет; изменение дефолтов не перезаписывает уже сохранённый выбор игрока.

### Типы поверхностей коллайдеров

`Collider.SurfaceType` — строковое описание поверхности, по умолчанию `Default`. Значение сохраняется в .level и префабах и само по себе не меняет физику или звук. В Properties Inspector доступны ручной ввод и список, задаваемый в настройках редактора:

```ini
[Physics]
Surfaces=Default, Concrete, Metal, Wood
```

Surfaces в секции [Physics] можно задать в общем DefaultSettings.ini либо переопределить в EditorSettings.ini; используется итоговое значение Settings. Пробелы вокруг имён, пустые элементы и точные повторы игнорируются. Default доступен всегда. Список служит подсказкой и не ограничивает значения, заданные кодом или загруженные из карты. Имена чувствительны к регистру. Изменение списка не переименовывает уже назначенные поверхности.
### Локализация текста

В DefaultSettings.ini секция [Localization] задаёт Tables (имена таблиц через запятую) и Language. JSON находится в Content/Localization/<таблица>.json. Загрузка выполняется один раз; после неё SetLanguage меняет язык и вызывает LanguageChanged.

```json
{
  "Languages": {
    "en": { "Translations": { "Ammo": ["Ammo: {0,4}"], "Chance": ["Chance: {0:P0}"] } },
    "ru": { "Translations": { "Ammo": ["Патроны: {0,4}"], "Chance": ["Шанс: {0:P0}"] } }
  }
}
```

```csharp
var text = LocalizationManager.GetStringFormat("Ammo", "UI", 12);
var chance = LocalizationManager.GetStringFormat("Chance", "UI", 0.5f);
```

GetString возвращает текст без форматирования. GetStringFormat использует стандартные правила string.Format: {0}, {0:F2}, {0,10}, {{ и }} для буквальных скобок. Числа и даты используют текущую культуру приложения; SetLanguage сам её не меняет. При ошибке формата или нехватке аргументов исходная строка возвращается без изменения, а ошибка с таблицей, ключом и языком записывается через Log.

Имена структурных полей Languages/Translations принимаются без учёта регистра, включая существующие languages/translations. Таблица требует непустой объект Languages. Для каждого языка нужен объект Translations, для каждого непустого ключа — непустой массив строк без null. Пустая строка перевода допустима. Повторные JSON-свойства и повторные обозначения языка без учёта регистра отклоняются. Таблица с ошибкой целиком пропускается, остальные продолжают загружаться. Отсутствие таблицы и ошибки чтения попадают в Log, включая лог-файл.

GetString и GetStringFormat всегда используют первый вариант массива (индекс 0). GetRandomString и GetRandomStringFormat явно выбирают случайный вариант; форматирование, резервный язык и диагностика у них работают так же, как у обычных методов. Если нужного перевода нет, используется en, затем сам ключ. Отсутствующие переводы и ошибки форматирования сообщаются один раз для соответствующей таблицы, ключа и языка; отсутствие загруженной таблицы — один раз на её имя.

### Шейдеры Details с instancing

DetailAsset поддерживает необязательные Shader, FragmentShader и ShaderParameters. Shader — имя вершинного шейдера без расширения в Content/Shaders; он должен использовать `layout(location = 3) in mat4 aInstanceModel`. Это проверяется по активному атрибуту программы. Обычный вершинный шейдер меша с uModel не подходит. FragmentShader задаёт фрагментный шейдер; если он отсутствует, используется Lit либо Unlit по флагу Lit ассета. Без новых полей старые Details рисуются прежними стандартными InstancedLit / InstancedUnlit.

```json
{
  "Mesh": "Examples/GrassBlade",
  "Texture": "WhitePixel",
  "Color": [0.25, 0.6, 0.2, 1.0],
  "Lit": true,
  "BackfaceCulling": false,
  "Shader": "InstancedWind",
  "ShaderParameters": {
    "uWindStrength": 0.15,
    "uWindSpeed": 2.0,
    "uWindBase": 0.0,
    "uWindHeight": 1.0,
    "uWindFrequency": 0.8,
    "uWindDirection": [1.0, 0.3]
  }
}
```

Для своей растительности назначьте меш, текстуру и Shader=InstancedWind в DetailAsset. InstancedWind.vert использует локальную высоту над uWindBase, делённую на uWindHeight: основание неподвижно, верх колышется сильнее. uWindDirection задаёт локальное направление X/Z, uWindStrength — амплитуду, uWindSpeed — скорость, uWindFrequency — различие фаз по мировому положению экземпляров. Нормали корректируются для изгиба, затем преобразуются матрицей экземпляра.

Параметры преобразуются по типам uniform, как у пользовательских шейдеров мешей; зарезервированные параметры движка нельзя задавать через ShaderParameters. Время uTime поступает из Time.ElapsedTime, uUnscaledTime — из Time.UnscaledElapsedTime. Пример использует uTime и при остановке игрового времени замирает. Для пользовательской анимации в режиме редактора требуется выбранный источник времени; сам шейдер не запускает игровые Update.

Размещения одного ассета продолжают объединяться в instanced-группу. Различающиеся программы или наборы параметров разделяются; параметры не перетекают между группами. Стандартные свет, туман, lightmap и переключатели предпросмотра сохраняются при использовании совместимых стандартных фрагментных шейдеров. Запечённый свет остаётся рассчитанным для исходной формы: деформация не пересчитывает GI и не меняет физическую геометрию. Настройки хранятся в DetailAsset; .level и префабы размещений продолжают ссылаться на ассет без копирования его шейдерных параметров.

DetailAsset.CastBakedShadow по умолчанию true. При значении false размещения ассета не перекрывают лучи запекателя и не служат поверхностями отскока GI. При Lit=true они продолжают получать прямой запечённый свет и GI от других поверхностей. Lightmap UV и области атласа сохраняются. Для Unlit флаг не включает приём освещения. После изменения требуется повторное запекание. Ассеты без нового поля сохраняют прежнее поведение.

### Очистка неиспользуемых lightmap

В Edit → Bake Lighting нажмите Clean unused lightmaps.... Редактор проверяет ссылки Lightmap во всех .level внутри Content/Levels, включая подпапки. Активная lightmap текущего мира дополнительно защищена, даже если новый результат запекания ещё не сохранён в уровень. В окне показываются относительные пути кандидатов, их размеры и общий объём. Сканирование не удаляет файлы; Delete listed files удаляет показанный список окончательно, Cancel закрывает окно без удаления.

Перед удалением ссылки проверяются заново. Если кандидат стал использоваться, исчез или изменился после просмотра списка, удаление не начинается: закройте окно и выполните новое сканирование. Файлы, появившиеся после просмотра, не удаляются по старому списку. При ошибке чтения любого уровня очистка блокируется, пока ошибка не устранена. Проверяются только .lightmap в Content/Lightmaps; другие файлы не удаляются. Сканирование не следует символическим ссылкам и junction и при их обнаружении останавливается. При ошибке файловой системы во время удаления сообщение содержит количество уже удалённых файлов; оставшиеся можно проверить новым сканированием.

Проверка охватывает уровни текущего Content и текущую активную lightmap. Если файл нужен для отдельно хранящейся резервной копии уровня вне Content/Levels, сохраните его самостоятельно перед очисткой. Bake и Clear по-прежнему не удаляют пакеты автоматически.
## Создание нового проекта

CreateProject.ps1 в корне движка создаёт готовый проект на OxygenGL. Нужны PowerShell 7 и .NET 8 SDK. Из папки движка:

```powershell
./CreateProject.ps1 -Name MyGame -Directory D:/RiderProjects
```

Результат — D:/RiderProjects/MyGame с решением MyGame.sln, проектом игры MyGame и проектом запуска редактора MyGame.Editor. В решение добавляются исходные проекты ShockGL, OxygenGL и редактора; библиотеки подключаются через ProjectReference, поэтому изменения движка редактируют его исходные файлы. Имя должно быть допустимым C#-идентификатором; существующая папка назначения не перезаписывается.

По умолчанию копируется подготовленный минимальный набор из Templates/StarterContent: SampleLevel.level с полом, PlayerStart и светом, базовые сущности, Default.jpg, шейдеры, шрифт с лицензией, профиль постобработки и иконки сущностей. Оригинальный набор не меняется. Для другого набора и расположения движка:

```powershell
./CreateProject.ps1 -Name MyGame -Directory D:/Games -EngineDirectory D:/Tools/ProjectShockGL -StarterContentDirectory D:/Assets/StarterContent
```

Генератор не переносит механики конкретной игры и отклоняет стартовые ассеты сущностей, ссылающиеся на сборки вне ShockGL/OxygenGL. Создаются минимальный Game, FlyingPlayer и FlyingCharacter: камера поворачивается мышью, WASD двигает относительно взгляда, Space/левый Ctrl — вверх/вниз, Shift — ускорение, Esc переключает режим курсора. CharacterController разрешает столкновения без гравитации. Скорость и чувствительность задаются в FlyingCharacter; это заменяемый код игры, а не новый обязательный контроллер ядра.

Откройте решение в Rider: MyGame запускает игру на SampleLevel, MyGame.Editor запускает редактор. Редактор автоматически открывает уровень из StartupLevel; другой уровень можно открыть через File → Open. Оба запуска в Debug используют исходный Content проекта: игровая сборка подставляет его путь в выходную копию DefaultSettings.ini, редактор наследует исходный общий файл через DefaultPath. Перемещение проекта требует пересборки Debug-сборки; при изменении расположения движка обновите ProjectReference. Копирование Content в выходные каталоги также настроено для обычной сборки и публикации.

В корне созданного проекта находится Publish.ps1 с уже указанными путями к его двум csproj. Запуск ./Publish.ps1 публикует игру и редактор отдельно в SingleFile, затем собирает общий dist. Игра называется по [Game] Name, редактор — Editor.exe; DefaultPath переводится на соседний DefaultSettings.ini, CustomPath очищается, Content сохраняет структуру. Предыдущий dist сохраняется. Общая реализация скрипта находится в Tools/Publish.ps1 движка; в новый проект копируется самостоятельная версия.

CreateProject по умолчанию проверяет сборку; -SkipBuild пропускает этот шаг. Если сборка не удалась, созданный проект остаётся на диске для исправления. Git-репозиторий автоматически не создаётся. Проверки генератора: ./tests/ProjectTemplateChecks/Run.ps1, либо с -Publish для проверки также опубликованных exe. Проверяются пути с пробелами, отсутствие зависимостей от конкретной игры, защита существующей папки, запуск из другой рабочей папки, активная камера, полёт без гравитации и столкновения с полом/стеной.
### Запуск генератора через BAT

В Windows запустите CreateProject.bat двойным щелчком: PowerShell запросит Name и Directory (родительскую папку проекта), после завершения окно останется открытым для чтения результата. Либо передайте параметры из терминала:

```powershell
.\CreateProject.bat -Name MyGame -Directory "D:\My Games"
```

BAT находит PowerShell 7 через PATH либо в стандартной папке Program Files/PowerShell/7, запускает соседний CreateProject.ps1 с -ExecutionPolicy Bypass только для дочернего процесса и передаёт параметры без изменения постоянной политики. Нужны установленные PowerShell 7 и .NET SDK. При запуске с параметрами BAT возвращает код завершения скрипта и не ждёт нажатия клавиши.


### Линии в игре

`LineComponent` рисует обращённую к камере полосу по массиву точек. Это обычная геометрия с проверкой глубины и туманом: стены закрывают линию. Компонент подходит для проводов, лучей и следов; провисание и расположение точек задаются игровым кодом.

```csharp
var line = AddComponent<LineComponent>();
line.Space = LineSpace.Local;
line.Points = [Vector3.Zero, new Vector3(0, 2, 0), new Vector3(1, 3, 0)];
line.Width = 0.05f;
line.Color = Color.White;
// line.Texture = Content.LoadTexture("Effects/Wire");
```

В `Local` точки следуют за трансформом владельца, учитывая `Scale` и `UseParentScale` компонента. В `World` точки уже заданы в мировых координатах и трансформ владельца их не меняет. `Offset` в обоих режимах прибавляется в мировых координатах. `Width` всегда задаёт полную толщину в мировых единицах. Массив `Points` и его элементы можно менять во время игры. Менее двух точек или нулевая толщина скрывают линию, совпадающие точки пропускаются.

Без текстуры используется белая текстура и `Color`. `TextureMode = LineTextureMode.Tile` (по умолчанию) повторяет текстуру вдоль линии один раз на мировую единицу. `LineTextureMode.Stretch` растягивает одну текстуру на всю длину полосы, включая все сегменты. Поперёк полосы используется весь диапазон UV. Доступны общие `SurfaceMode`, `AlphaCutoff`, `Shader`, `ShaderParameters`, `Lit`, `IgnoreDepth` и `RenderOrder`. По умолчанию линия Unlit и Transparent. Прозрачные линии сортируются целиком, поэтому пересечения нескольких прозрачных поверхностей могут иметь обычные ограничения такой сортировки. Соседние сегменты используют общую пару краёв на каждой точке, поэтому повороты соединяются без щелей. На поворотах используется угловой стык; его вытягивание ограничено четырьмя половинами толщины, чтобы острые углы не создавали длинных шипов. Концы всей полосы плоские. При полном развороте линия может накладываться сама на себя. Объёмная трубка и автоматическое провисание не создаются.

Полоса пересчитывается для каждой камеры, включая камеры захвата. GPU-буферы переиспользуются и освобождаются при уничтожении компонента.

### Игровая консоль логов

В запущенной игре клавиша **~ / `** (клавиша под Esc) открывает и закрывает консоль. Колесо мыши прокручивает историю. Обычные сообщения `Log.Print` белые, предупреждения `PrintWarning` жёлтые, ошибки `PrintError` красные. История содержит последние 1000 сообщений текущего процесса, включая сообщения до открытия консоли. Новые сообщения автоматически показываются внизу; при прокрутке вверх просмотр остаётся на истории.

Консоль рисуется виджетами движка поверх игрового Canvas и существует независимо от HUD уровня. При открытии клавиатурный ввод, кнопки мыши и движение мыши через `Input` блокируются для игры, курсор показывается. При закрытии восстанавливается предыдущий режим курсора; кадр закрытия также не передаёт нажатия игре. Текущий режим Player Game / UI и его разрешение ввода не изменяются. `Input.GameplayBlocked` позволяет проверить захват в собственном коде ввода. Прямое обращение к сторонним устройствам ввода в обход `Input` этой блокировкой не охватывается.

Консоль доступна в самостоятельной игре и при запуске через Play; в самом редакторе она не создаётся. Игра продолжает симуляцию, пауза автоматически не включается. Используется шрифт `Content/Fonts/NotoSans-Regular.ttf`, как в отладочных показателях. Запись в файл лога и системную консоль сохраняется. Ввод команд описан ниже.

#### Команды консоли

Публичный статический метод с `[ConsoleCommand]` становится командой. Загруженные сборки игры обнаруживаются автоматически; для явной регистрации доступен `ConsoleCommands.RegisterAssembly(assembly)`. Имя команды должно быть уникальным; конфликтующие имена блокируются с диагностикой. Методы возвращают `void`. Поддерживаются `int`, `float`, `double`, `bool`, enum и последний параметр `string`.

```csharp
using ProjectShockGL;

public static class GameCommands
{
    [ConsoleCommand("game.message", "Вывести сообщение несколько раз")]
    public static void Message(int count, string text)
    {
        for (var i = 0; i < count; i++) Log.Print(text);
    }
}
```

В консоли: `game.message 2 Привет из игры`. Аргументы разделяются пробелами; последний строковый параметр получает остаток строки целиком, без кавычек. Строковый параметр допускается только последним, чтобы разделение было однозначным. Числа вводятся с точкой, bool — `true` / `false`, enum — по имени без учёта регистра. Пустая строка как обязательный аргумент не передаётся.

`help` показывает команды и параметры, `help game.message` фильтрует список. Enter выполняет команду, ↑ / ↓ переключают последние 100 введённых команд и возвращают черновик. ← / →, Home / End, Backspace / Delete редактируют строку. Ошибки аргументов и исключения команд выводятся в Log и не закрывают игру. `ConsoleCommands.Execute(text)` позволяет выполнить ту же команду из C#; возвращает признак успеха. Произвольный C# не выполняется.

#### Build & Play

Кнопка **Build & Play** сохраняет текущий уровень, собирает проект игры в фоне и только после успешной сборки запускает сохранённый уровень отдельным процессом. Во время сборки редактор остаётся отзывчивым; повторные Play и Build & Play заблокированы. При ошибке сборки игра не запускается. Окно **Build Output** показывает результат компиляции с прокруткой и кнопкой Copy. Обычная кнопка Play по-прежнему запускает готовый exe без сборки.

В `EditorSettings.ini`:

```ini
[Play]
Executable=путь/к/собранной/игре.exe
ProjectPath=путь/к/игре.csproj
BuildConfiguration=Debug
```

Относительные пути считаются от файла настроек. `Executable` должен соответствовать выбранной конфигурации сборки. Нужен установленный .NET SDK, доступный через `dotnet`. Шаблон нового проекта заполняет пути автоматически. В опубликованной игре без исходников используется обычный Play; Build & Play требует доступного проекта. Запускается файл уровня, сохранённый перед началом сборки; дальнейшие несохранённые правки в него не попадут.

#### Количество отскоков GI

`BounceCount` в Bake Lighting задаёт число диффузных отражений: 0 оставляет прямой Baked-свет, тени и исходный Ambient без GI; 1 сохраняет прежний расчёт; 2 и больше добавляют последующие отражения. По умолчанию 1, в том числе у старых уровней без этого поля. Настройка сохраняется в `.level`, поддерживает Undo/Redo. Допустимый диапазон — 0–32. Флажок Diffuse GI по-прежнему отключает GI независимо от количества отскоков.

GI samples задаёт число путей на точку, BounceCount — максимальную длину каждого пути. Цвет каждой отражающей поверхности ослабляет и окрашивает дальнейший свет. Ambient не отражается; IndirectStrength применяется к итоговому GI один раз. Большая глубина увеличивает время запекания и может потребовать больше samples для уменьшения шума, но формат lightmap и стоимость отрисовки игры не меняются. Для нового результата требуется повторное запекание.

### ShaderAsset: текстовый формат описания поверхности

Реализованы данные, чтение и сохранение `.shader`, а также разбор и проверка типов выражений: `ProjectShockGL.Core.ShaderAsset`. Доступна генерация GLSL для Lit / Unlit; загрузка через Content и назначение компонентам доступны; Shader Editor доступен через Edit → Shader Editor. Выражения исполняются только при отдельной компиляции полученных GLSL-исходников. Существующие GLSL-шейдеры продолжают использоваться прежним способом. Рабочий пример формата находится в [examples/ItemGlow.shader](examples/ItemGlow.shader).

```text
Version = 1
Surface = Lit
Fog = ApplyFog

Parameters
    MainTexture: Texture
    Tint: Color = White
    GlowColor: Color = Color(0.25, 1, 0.5, 1)
    Strength: Float = 1
    Power: Float = 3
    ApplyFog: Bool = true

Outputs
    BaseColor = Sample(MainTexture, UV) * Tint
    Emission = Fresnel(WorldNormal, ViewDirection, Power)
        * RGB(GlowColor) * Strength
    Alpha = 1
```

Порядок файла: заголовки, затем необязательный Parameters, затем необязательный Outputs. `Surface` обязателен: `Lit` или `Unlit`. `Version` по умолчанию 1, `Fog` по умолчанию On. Регистр имён значим. Пустые строки и отдельные строки комментариев с `//` или `#` пропускаются. Фигурные скобки и точки с запятой не нужны; комментарии после значения в той же строке не поддерживаются. Отступы продолжения многострочного выражения обязательны.

Типы параметров и примеры начальных значений:

| Тип | Пример |
|---|---|
| Bool | `ApplyFog: Bool = true` |
| Int | `Count: Int = 2` |
| Float | `Strength: Float = 1.25` |
| Color | `Tint: Color = White` или `Color(1, 0.5, 0.25, 1)` |
| Vector2 | `UVScale: Vector2 = Vector2(2, 2)` |
| Vector3 | `Offset: Vector3 = Vector3(0, 0.1, 0)` |
| Texture | `MainTexture: Texture` или `MainTexture: Texture = Environment/Wall` |

Для Color допустимы именованные цвета нашего Color; четвёртый компонент необязателен и равен 1. Цвета могут иметь HDR-компоненты. Числа используют точку независимо от языка Windows; NaN и бесконечность запрещены. У Texture начальное значение — относительное имя ресурса с `/`, оно не загружает изображение. Отсутствие значения или `None` означает незаданную текстуру; конкретный запасной ресурс определим при подключении рендера. Для остальных типов начальное значение обязательно.

`Fog = On` всегда включает участие в общем тумане, `Fog = Off` исключает его. `Fog = ApplyFog` ссылается на объявленный Bool-параметр. Также принимаются `true` и `false`. Генератор применяет настройку поверх общего uFogEnabled: On разрешает туман окружения, Off исключает его, Bool-параметр разрешает или исключает его во время отрисовки.

Допустимые выходы: BaseColor, Emission, Alpha и VertexPosition. Они необязательны. Будущий контракт: BaseColor — цвет поверхности до освещения, Emission — дополнительный RGB-свет, Alpha — прозрачность, VertexPosition — локальное положение вершины. Отсутствующие выходы сохраняют стандартное поведение основы. Выражения сохраняются как текст и при загрузке проверяются: неизвестные функции и имена, неверные типы аргументов, операций и выходов, а также недоступные на вершинном этапе данные отклоняются. Генератор ниже преобразует проверенные выражения в GLSL; самостоятельного CPU-вычисления выражений нет. SceneColor и SceneDepth не реализованы.

Имена параметров — латинские буквы, цифры и `_`, начиная с буквы или `_`. Имена заголовков и подготовленных данных, например UV, WorldNormal, ViewDirection и Time, зарезервированы для следующих этапов. Дубликаты, неизвестные секции, неверные типы значений и ошибочная ссылка Fog отклоняются с указанием файла и строки. Для ошибок выражений указываются точные строка и столбец.

```csharp
var asset = ShaderAsset.Read(path);
var surface = asset.Surface;
var strength = (float)asset.Parameters["Strength"].DefaultValue!;
var emission = asset.Outputs[ShaderAssetOutput.Emission];
asset.Write(otherPath);
// Для текста из будущего редактора:
var parsed = ShaderAsset.Parse(sourceText, "ItemGlow.shader");
var normalizedText = parsed.ToSource();
```

`Write` сначала проверяет данные, затем заменяет файл через временный файл. `ToSource` сохраняет данные и выражения в нормализованном виде, но не сохраняет комментарии и исходное оформление. Проверки формата: `dotnet run --project tests/ShaderAssetChecks/ShaderAssetChecks.csproj`.

#### Выражения ShaderAsset

`ShaderAsset.Parse`, `Read`, `Validate` и `Write` проверяют выражения. `ParseExpressions()` возвращает доступное только для чтения дерево типизированных узлов `ShaderExpression`: литерал, имя, унарная операция, бинарная операция и вызов функции. Каждый узел имеет Type и Location. Текст Outputs остаётся исходником; дерево строится заново при проверке, поэтому изменение выражения или типа параметра не оставляет устаревший результат.

Доступны `+`, `-`, `*`, `/`, унарные `+` / `-`, круглые скобки. Умножение и деление выполняются раньше сложения и вычитания; операции одного приоритета группируются слева. Int и Float совместимы с повышением до Float при смешивании. Векторы и Color допускают покомпонентную арифметику с тем же типом и со скаляром. Bool и Texture в арифметике запрещены, Vector2 и Vector3 между собой не смешиваются, Color явно преобразуется в RGB через `RGB`.

Числовые литералы: `1`, `0.5`, `.5`, `1e-2`; целые имеют тип Int, дробные и экспоненциальные — Float. Также доступны `true` и `false`. Не поддерживаются присваивания внутри выражений, сравнения, логические операции, доступ к произвольным полям, циклы и повторные присваивания. Пользовательские функции описаны ниже.

| Функция | Аргументы и результат |
|---|---|
| Sample | Texture, Vector2 → Color; только пиксельные выходы |
| RGB | Color → Vector3 |
| Sin / Cos | скаляр → Float; Vector2 / Vector3 → тот же тип, углы в радианах |
| Normalize | Vector2 / Vector3 → тот же тип |
| Dot | два одинаковых типа Vector2 или Vector3 → Float |
| Fresnel | Vector3 normal, Vector3 viewDirection, числовая степень → Float |
| Lerp | два значения одного числового типа (или Int и Float), скалярный коэффициент; скалярный результат Float, иначе тип исходных значений |
| Clamp | числовое значение, минимум и максимум того же типа либо два скаляра |
| Vector2 | один скаляр для всех компонентов или два скаляра |
| Vector3 | один скаляр, три скаляра или Vector2 и скаляр |
| Color | один скаляр, три/четыре скаляра либо Vector3 и альфа-скаляр |

Типы выходов: BaseColor принимает Color или Vector3; Emission и VertexPosition — Vector3; Alpha — Float или Int. Например, нулевой Emission записывается как `Vector3(0)`, а не просто `0`. Встроенные данные поддерживаются генератором GLSL:

- Vector2: UV, ScreenSize; ScreenUV доступен только пиксельным выходам.
- Vector3: LocalPosition, WorldPosition, LocalNormal, WorldNormal, Normal (псевдоним WorldNormal), CameraPosition, CameraForward, CameraRight, CameraUp. ViewDirection — только пиксельным выходам.
- Float: Time, UnscaledTime.

В VertexPosition запрещены ScreenUV, ViewDirection и Sample. Произвольные текстуры из вершин без явно определённого уровня детализации пока не поддерживаются. SceneColor и SceneDepth неизвестны и отклоняются.

`ShaderAssetException` содержит `Location.Source`, `Line`, `Column` (с единицы). Для прочитанного ассета координаты относятся к исходному файлу, включая отступы, переносы и пропущенные строки комментариев. Пример: `ItemGlow.shader(16,11): Unknown name 'GlowColour'.` Для выражения, заменённого непосредственно через C#, координаты считаются от начала нового выражения с именем выхода в Source. Ограничения сложности: 16384 символа на выражение, 128 уровней вложенности и 16 аргументов в вызове. Content загружает ShaderAsset, а компоненты используют кэшируемые программы. Изменение параметров влияет на следующий draw, изменение исходника требует явной перезагрузки и переназначения ассета.

#### Генерация GLSL из ShaderAsset

`ProjectShockGL.Rendering.ShaderAssetGenerator.Generate` принимает проверяемый ShaderAsset и соответствующие ему шаблоны Lit или Unlit. Возвращает `ShaderAssetSources`: VertexSource, FragmentSource и таблицу ParameterUniforms (имя параметра ассета → безопасное имя uniform). Метод не создаёт GPU-ресурсов, не загружает текстуры и не меняет кэш Content.

```csharp
var asset = ShaderAsset.Read(path);
var shaderDirectory = Path.Combine(contentDirectory, "Shaders");
var sources = ShaderAssetGenerator.Generate(asset,
    File.ReadAllText(Path.Combine(shaderDirectory, asset.Surface + ".vert")),
    File.ReadAllText(Path.Combine(shaderDirectory, asset.Surface + ".frag")));
// sources.VertexSource и sources.FragmentSource — GLSL 330 для отдельной компиляции.
// sources.ParameterUniforms["Strength"] — имя uniform для этого параметра.
```

Используются существующие шаблоны с комментариями-маркерами ShaderAsset. В исходных шаблонах маркеры не меняют поведение: старые GLSL-шейдеры и `// @lit` продолжают работать. Шаблоны без требуемых маркеров отклоняются с понятной ошибкой. Шаблон должен соответствовать Surface; копии в StarterContent и Templates/StarterContent обновлены.

- BaseColor типа Color задаёт RGB и исходную Alpha. BaseColor типа Vector3 задаёт только RGB, исходная Alpha остаётся равной альфе обычной текстуры, умноженной на альфу цвета объекта. Без BaseColor используется обычная текстура × цвет объекта.
- Явный Alpha переопределяет исходную альфу. Cutout сравнивает её с uAlphaCutoff, Transparent передаёт её в результат, Opaque по-прежнему выводит альфу 1. Режим поверхности остаётся настройкой рендера.
- Lit использует полученный RGB в общем расчёте Ambient / lightmap и Realtime-света. Второй Ambient поверх lightmap не добавляется. Unlit не использует источники света.
- Emission добавляется после освещения и до тумана. Без Emission дополнительное свечение равно нулю.
- Fog = On подчиняется общему включению тумана; Off исключает его; ссылка на Bool-параметр позволяет переключать участие. Unlit также может использовать туман.

Числовые, цветовые и векторные параметры получают начальные значения непосредственно в uniform-объявлениях GLSL. Texture получает sampler2D без автоматической загрузки ресурса: загрузку, запасную текстуру и назначение texture unit добавим при интеграции с Content. Имена не совпадают с системными uniform-переменными; для изменения параметров используется возвращённая таблица ParameterUniforms. Изменение uniform не требует повторной генерации.

Генератор поддерживает арифметику, преобразования и функции проверенного дерева. Color из одного скаляра означает RGB из этого скаляра и Alpha = 1; из трёх — RGB и Alpha = 1; из четырёх — RGBA. Normalize использует защиту от нулевой длины; Fresnel — `pow(clamp(1 - dot(normalize(N), normalize(V)), 0, 1), Power)` с той же защитой. Обработка очень глубокого дерева ограничена 256 уровнями с диагностикой вместо переполнения стека.

Для доступных пиксельных данных сформированы GLSL-связи с varyings и системными uniform-переменными. Renderer заполняет время, камеру и размер viewport текущего прохода; при ручной компиляции и рисовании напрямую через OpenGL эти значения передаёт вызывающий код. VertexPosition генерируется в вершинный этап; его координаты и ограничения описаны ниже. Instancing поддерживается отдельным вариантом генерации; SceneColor и SceneDepth не подключены.

Проверки: `dotnet run --project tests/ShaderAssetRenderChecks/ShaderAssetRenderChecks.csproj`. Они создают скрытый OpenGL-контекст, компилируют и линкуют новые и старые программы, проверяют пиксели Lit / Unlit, свет, lightmap, Френель, Alpha, туман и изменение параметров.

#### VertexPosition и данные текущего прохода

VertexPosition возвращает новое локальное положение вершины. Оно вычисляется до uModel, uView и uProjection. Без выхода используется исходная позиция меша. Пример [examples/Wind.shader](examples/Wind.shader) показывает колыхание с Amplitude и Speed. Цвет, Emission, Alpha и Fog работают вместе с деформацией, параметры объявляются в обоих этапах с одинаковыми начальными значениями.

| Данные | В VertexPosition | В пиксельных выходах |
|---|---|---|
| LocalPosition | Исходное локальное положение вершины | Интерполированное локальное положение после деформации |
| WorldPosition | Исходное положение после трансформа объекта | Положение поверхности после деформации и трансформа объекта |
| LocalNormal | Нормализованная исходная локальная нормаль | Интерполированная нормализованная исходная локальная нормаль с учётом обратной стороны |
| WorldNormal / Normal | Исходная нормаль через inverse-transpose uModel | Та же нормаль после интерполяции и нормализации, с учётом обратной стороны |
| UV | Координаты вершины с обычным UV-преобразованием основы | Интерполированные UV |
| CameraPosition | Мировое положение камеры текущего прохода | То же |
| CameraForward / Right / Up | Мировые направления камеры текущего прохода | То же |
| Time / UnscaledTime | Time.ElapsedTime / Time.UnscaledElapsedTime | Те же значения кадра |
| ScreenSize | Размер текущего viewport в пикселях | То же |
| ScreenUV | Недоступен | gl_FragCoord относительно начала и размера текущего viewport, начало снизу слева |
| ViewDirection | Недоступен | Нормализованное направление от деформированной поверхности к камере |

Renderer передаёт данные камеры из BeginDraw/BeginFrame, без обращения к глобальной Camera.Active. Поэтому камера наблюдения получает собственные данные. Размер viewport учитывает RenderTexture, ResolutionScale и смещение viewport; это не обязательно размер основного окна. Системные параметры защищены от переопределения через ShaderParameters.

Нормали после произвольной деформации автоматически не пересчитываются: сильный изгиб может потребовать отдельного будущего выхода нормали. Изменение вершин выполняется только на GPU: CPU-границы, коллайдер, Raycast, форма для запекания и lightmap UV не меняются. Для больших смещений нужно учитывать исходные границы при отсечении. Details используют отдельный вариант с instancing; SceneColor и SceneDepth остаются отдельным этапом.

#### Назначение ShaderAsset через Content

Файлы находятся в `Content/Shaders`, например `Content/Shaders/ItemGlow.shader`. `Content.LoadShaderAsset("ItemGlow")` читает, проверяет и кэширует описание. Расширение `.shader` необязательно. Компиляция GPU-программы выполняется при первом использовании компонента, отдельными вариантами для обычных мешей и instancing. Программы и загруженные текстуры принадлежат Content и освобождаются через UnloadAll; уничтожение одного объекта не удаляет общую программу.

```csharp
var mesh = AddComponent<MeshComponent>();
mesh.Mesh = Content.LoadMesh("Props/Box");
mesh.Texture = Content.GetWhitePixel();
mesh.ShaderAsset = Content.LoadShaderAsset("ItemGlow");
mesh.ShaderParameters.Set("GlowColor", Color.Green);
mesh.ShaderParameters.Set("Strength", 2f);
mesh.ShaderParameters.Set("MainTexture", "Props/Box");
// Можно передать уже загруженную Texture:
// mesh.ShaderParameters.Set("MainTexture", texture);
```

Такие же ShaderAsset и ShaderParameters доступны у BillboardComponent. У BrushBox назначаются самому объекту и применяются ко всем его граням; обычные настройки текстур и UV каждой грани сохраняются. Незаданный Texture-параметр берёт текстуру конкретного draw (у браша — текстуру группы граней). Именованный Texture-параметр ассета или переопределение заменяет этот источник. Нужен относительный ресурс без расширения; поиск PNG, затем JPEG, специальное имя WhitePixel означает белую текстуру.

```csharp
brush.ShaderAsset = Content.LoadShaderAsset("ItemGlow");
brush.ShaderParameters.Set("Strength", 0.5f);
```

Параметры задаются по именам из Parameters, без внутренних uniform-имён. Bool задаётся через bool, цвет через Color/Vector4, векторы через Vector2/Vector3, Int через int, Float через float или int. Неизвестные имена и несовместимые значения дают ошибку. Начальные значения восстанавливаются для каждого draw: изменение одного объекта не переносится на другой. `ShaderParameters.Remove(name)` возвращает начальное значение, Clear снимает все переопределения. Текстуры используют отдельные texture units, не занимая базовую текстуру и lightmap; их привязки восстанавливаются после draw. Чтение текущей текстуры захвата через параметр заменяется WhitePixel во избежание обратной связи.

ShaderAsset имеет приоритет над прежним Shader, а его Surface определяет Lit/Unlit независимо от флага компонента. `ShaderAsset = null` возвращает прежний путь Shader/Lit. Старые GLSL и их параметры работают как раньше. Пользовательские ShaderAsset исключаются из обычного статического батчинга; Details сохраняют instancing.

В JSON DetailAsset добавлено необязательное поле ShaderAsset:

```json
{
  "Mesh": "Plants/Grass",
  "Texture": "Plants/Grass",
  "ShaderAsset": "Wind",
  "ShaderParameters": {
    "Amplitude": 0.1,
    "Speed": 2.0
  }
}
```

ShaderAsset имеет приоритет над Shader/FragmentShader и Lit. Старые Details без этого поля остаются рабочими. Параметры общие для всех экземпляров одного DetailAsset; их можно менять во время игры:

```csharp
var grass = Content.LoadDetail("Grass1");
grass.ShaderParameters["Amplitude"] = 0.2f;
grass.ShaderParameters["Speed"] = 3f;
```

Значения подхватываются при следующей отправке группы на отрисовку, без пересборки instance-буфера и компиляции шейдера. Параметры отдельных экземпляров пока не поддерживаются.

Загруженное описание не следует редактировать для изменения формулы: кэшированная программа использует снимок исходника. Для нового содержимого файла используйте `Content.LoadShaderAsset(name, reload: true)` и переназначьте полученный объект компонентам; неудачное чтение оставляет прежний кэш. Старые программы сохраняются до выгрузки Content, чтобы существующие объекты продолжали работать. Автоматического hot reload нет. Перезагрузка уже созданных групп Details не выполняется автоматически.

Inspector и новые поля сериализации ShaderAsset для компонентов/BrushBox пока не добавлены. Shader Editor описан ниже. Назначение компонентам выполняется из C#; у Details ссылка и начальные параметры хранятся в его JSON-ассете. Изменения ShaderParameters в игре не переписывают файлы. Геометрия для коллизий и запекания остаётся исходной; шейдерная деформация, произвольные цветовые формулы и Emission не рассчитываются CPU-бейкером.

#### Shader Editor

Открывается через Edit → Shader Editor. Слева — исходный текст с номерами строк, справа — живой предпросмотр на сфере, кубе или плоскости. Зажатая ПКМ вращает камеру предпросмотра, колесо приближает и отдаляет. По умолчанию используются тёмный фон, нейтральный Ambient и отключённый туман. Use scene environment включает окружение текущего уровня; источники света сцены по-прежнему учитываются. Настройки окружения восстанавливаются после отрисовки предпросмотра; камера игры не переключается, игровой мир не изменяется. Параметры для проверки меняются в разделе Parameters исходника.

New создаёт пример Lit с Френелем. Open читает `.shader` из Content/Shaders, включая файл с ошибками, который нужно исправить. Compile проверяет описание, генерирует GLSL, компилирует GPU-программу и выполняет пробную отрисовку. Только успешный результат заменяет предпросмотр. Ошибка оставляет последнюю рабочую программу; сообщение об ошибке остаётся под редактором. Для ошибок описания указываются строка и столбец, кнопка с координатами прокручивает текст к строке. Ошибки драйвера GLSL показываются полным сообщением о сгенерированном коде.

Save сохраняет открытый файл без диалога; для нового документа предлагает имя. Save As сохраняет в другой файл и переключает документ на него. Файл должен иметь расширение `.shader` и находиться внутри Content/Shaders. Сохраняется исходный текст с комментариями и оформлением, а не нормализованный ToSource. Сохранение не компилирует шейдер: черновик с ошибками тоже можно записать, но Content отклонит его при загрузке. Закрытие окна, New, Open и выход из редактора предлагают Save / Discard / Cancel при несохранённых изменениях.

Compile вызывается явно, а не после каждого символа. Open и New делают первую попытку компиляции автоматически. Изменённый исходник помечается как не скомпилированный; работающая картинка при этом относится к последнему успешному Compile. Программы предпросмотра принадлежат окну, не накапливаются в Content и освобождаются при успешной замене или закрытии вместе с RenderTexture и мешами. Save не переназначает шейдеры уже существующим объектам сцены и не выполняет автоматический hot reload.

Текстовый ввод использует стандартные Undo/Redo, выделение и буфер обмена ImGui; есть вертикальная прокрутка общего поля с номерами строк и горизонтальная прокрутка текста. Подсветка синтаксиса и автодополнение пока не добавлены. Максимальная длина исходника в окне — 262143 символа.

### Каталог встроенных функций и данных ShaderAsset

ShaderBuiltinCatalog (пространство имён ProjectShockGL.Core) — общий каталог для проверки выражений, генерации GLSL и будущих подсказок редактора:

- Data — словарь готовых данных по имени; запись содержит Name, Type, Stages и Description.
- Functions — словарь функций по имени; запись содержит Name, Stages, Description и Signatures.
- Каждая сигнатура содержит точные типы аргументов Parameters и тип результата ReturnType. Перегрузки с Int и Float перечислены отдельно.
- ShaderStage.Vertex и ShaderStage.Pixel определяют доступность. Sample, ScreenUV и ViewDirection доступны только в Pixel; остальные существующие функции и данные — в обоих этапах.

Например, ShaderBuiltinCatalog.Functions["Fresnel"].Signatures возвращает допустимые варианты вызова, а ShaderBuiltinCatalog.Data["Time"].Description — описание времени. Каталог доступен только для чтения. Параметры, объявленные в разделе Parameters, принадлежат конкретному ассету и не входят в этот каталог.

Правила GLSL связаны с записями каталога; формат .shader, доступные операции и их поведение не изменились. Пользовательские функции описаны в следующем разделе.

### Пользовательские функции ShaderAsset

Необязательный раздел Functions располагается после Parameters и перед Outputs. Пример:

~~~text
Surface = Lit

Parameters
    GlowColor: Color = Color(0.25, 1, 0.5, 1)
    Strength: Float = 1
    Power: Float = 3

Functions
    GetGlow(normal: Vector3, view: Vector3): Vector3
    {
        edge: Float = Fresnel(normal, view, Power)
        intensity: Float = edge * Strength
        glow: Vector3 = RGB(GlowColor) * intensity

        return glow
    }

Outputs
    Emission = GetGlow(WorldNormal, ViewDirection)
~~~

Аргументы, промежуточные значения и результат имеют явные типы. Тип выражения должен точно совпадать с объявленным: для Float используйте 1.0, если выражение иначе имеет тип Int. Для преобразования скаляра в вектор используйте Vector2 / Vector3. Bool, Int, Float, Color, Vector2 и Vector3 допустимы для аргументов, значений и результата; Texture можно передавать аргументом для Sample, но нельзя возвращать или сохранять в промежуточное значение.

Каждое объявление и return начинаются с отдельной строки; выражение может продолжаться на следующих строках. Открывающая фигурная скобка может стоять после сигнатуры или на следующей строке, закрывающая — на отдельной строке. Точки с запятой не нужны и не поддерживаются. Пустые строки и комментарии целыми строками работают как в остальных разделах.

Промежуточные значения неизменяемы и доступны только после объявления. Имена аргументов и промежуточных значений не должны повторяться, скрывать параметры ассета, функции и встроенные данные. После return другие выражения запрещены; return обязателен.

Можно вызывать встроенные и другие пользовательские функции, в том числе объявленные ниже. Перегрузок нет: у каждой пользовательской функции уникальное имя. Прямая и косвенная рекурсия запрещены. Проверяются даже функции, не используемые в Outputs. Ограничения: 128 функций, 16 аргументов, 256 промежуточных значений на функцию и глубина цепочки вызовов до 64 при проверке.

Функция имеет доступ к Parameters и готовым данным текущего прохода. Использование Sample, ScreenUV или ViewDirection делает её доступной только в Pixel; это ограничение передаётся вызывающим функциям. Если вызвать такую функцию из VertexPosition, ошибка укажет на вызов в исходном .shader. Ошибки внутри тела сообщают строку и столбец проблемного выражения.

В GLSL создаются обычные функции и локальные значения с безопасными внутренними именами. Необходимые готовые данные передаются из текущего этапа рендера; параметры ассета остаются uniform и меняются обычным ShaderParameters из C#. Поддерживаются Lit / Unlit, обычная отрисовка и instancing.

Примеры с функциями: docs/examples/ItemGlow.shader и docs/examples/Wind.shader. Новый документ в Shader Editor также содержит GetGlow.

При создании ассета из C# свойство ShaderAsset.Functions — словарь: ключом служит имя функции, значением — полный текст её объявления с телом. ToSource / Write сохраняют Functions, повторная проверка учитывает изменения текста. Старые ассеты без Functions продолжают работать, Version остаётся 1.
### Reference в Shader Editor

Кнопка Reference рядом с Compile открывает справку из общего ShaderBuiltinCatalog. Вкладки Functions и Built-in Data содержат поиск по имени, типам, сигнатурам, доступности Vertex / Pixel и описанию. Раскройте запись, чтобы увидеть описание, все допустимые сигнатуры и полный пример шейдера. Copy example копирует пример; справка не изменяет редактируемый исходник и не запускает его компиляцию.

У примера отдельно указан этап Vertex или Pixel: например, Fresnel поддерживает оба этапа, но пример с ViewDirection работает только в Pixel. Built-in Data относятся к текущему проходу рендера; Parameters остаются собственными параметрами ассета.

Описания в справке даны на английском, как остальной интерфейс редактора. Примеры хранятся в самом каталоге и проходят разбор и компиляцию GLSL в проверках.

В предпросмотре Shader Editor режим Surface Mode по умолчанию Opaque: поверхности записывают глубину и правильно перекрывают друг друга. Для проверки Alpha явно выберите Cutout или Transparent; этот выбор относится только к предпросмотру и не записывается в ShaderAsset.
### Компоненты векторов и Color в ShaderAsset

Поддерживается выбор одной компоненты с результатом Float:

| Тип | Компоненты |
|---|---|
| Vector2 | .x, .y |
| Vector3 | .x, .y, .z |
| Color | .r, .g, .b, .a |

Можно обращаться к готовым данным, параметрам, аргументам, промежуточным значениям, результатам вызовов и выражениям в скобках: UV.x, Tint.a, Sample(MainTexture, UV).r, (RGB(Tint) * 2).z. Выбор компоненты выполняется до умножения и сложения; -UV.x означает отрицательную U-координату.

~~~text
Surface = Unlit

Parameters
    Tint: Color = Color(0.2, 0.8, 1, 0.5)

Functions
    GetGradient(uv: Vector2): Color
    {
        u: Float = uv.x
        v: Float = uv.y

        return Color(u * Tint.r, v * Tint.g, Tint.b, Tint.a)
    }

Outputs
    BaseColor = GetGradient(UV)
    Alpha = GetGradient(UV).a
~~~

Проверяется соответствие типу: UV.z и Tint.x недопустимы. У скаляров, Bool и Texture компонентов нет. Многокомпонентные swizzle вроде .xy и .rgb пока не поддерживаются; для RGB у Color остаётся RGB(color). Ограничения этапов сохраняются: ScreenUV.x и ViewDirection.z доступны только в Pixel, в том числе через пользовательские функции.

Reference показывает допустимые компоненты из ShaderBuiltinCatalog.Components; примеры UV, ScreenUV, Vector2, Vector3 и Color используют новый синтаксис и проходят проверки.