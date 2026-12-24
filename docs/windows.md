# Windows 桌面试用版

在 Windows 11 x64 上双击 `dist/win-x64/Yxrl.exe`。它包含 .NET 桌面运行时，以普通用户身份运行。首次解包运行时可能需要几秒。原时间位置已由优效接管时，请先从优效菜单正常退出。若任务栏自动隐藏，将鼠标移到屏幕边缘，系统任务栏展开后即可看到两行时钟。

## 在任务栏使用

- 左键点击时间，月历会在当前应用窗口前方打开，再点一次或按 Esc 收起。未固定时，鼠标连续离开月历和左侧日详情 5 秒会收起。开启「点击月历外自动收起」时，点击两窗之外也会收起。
- 点击右下角齿轮旁的图钉，月历和左侧日详情会持续显示。再次点击恢复自动收起。固定状态在本次运行期间保留，右键日期菜单、提醒编辑和拖动尺寸时会暂停自动收起。
- 拖动月历的边缘或角来调整窗口大小。时间、日期格和天气字号随可用宽高缩放，六周月份也能整页显示。同一次运行中，收起再打开会沿用调过的尺寸。
- 点击日期，在月历左侧查看农历、干支、节日、节气和当日宜忌。也可点月历右下摘要卡旁的「详情 ›」展开或收起。再次点击同一天、按 Esc 或点详情的关闭按钮即可收起。点另一天直接切换内容。左右翻月，「今天」回到系统日期。方向键选日，Page Up / Page Down 翻月，Home 回到今天。
- 右键日期并点「新建提醒…」，可以为该日期添加一次性弹框提醒。键盘可先选日期，再按 Shift+F10。
- 点月历右下角齿轮打开独立的设置窗口。再次双击 EXE 也会进入同一个窗口。任务栏原位置会按可用宽高自动缩字、折行，同时显示两行格式的内容。
- 「日历设置」可设置农历、休班、邻月日期、12 小时制、周首日和 ISO 周号范围。范围包含起止两天，范围内保留原周号。中国休班数据覆盖 2026、2027 两年，普通周末以颜色标出。
- 首次使用天气时，点月历右上角玻璃天气卡（或设置中的「城市与天气」），输入城市名，按回车搜索，选择城市后点「应用设置」。如果搜索提示系统代理连接失败，勾选「直连天气服务」后重新搜索。天气卡显示当前气温、天气现象、美标 AQI 和观测时间。
- 月历的玻璃天气图标随实况和城市日照变化（晴天太阳、日出日落、晴夜、雨滴下落、雷雨、下雪等），悬停可查看气温范围、美标 AQI 及同日日出日落时刻，界面不展示数据来源信息。
- 「关于」中的「退出日历」释放任务栏位置，Windows 原时钟随即恢复。
- 在「设置 → 软件设置」勾选「随系统自动运行」并点击「应用设置」，当前 Windows 用户登录时会启动 YXRL。此项默认关闭。如果曾在 Windows「设置 → 应用 → 启动」中禁用 YXRL，也需要在那里开启。若移动了 `Yxrl.exe`，从新位置启动后先关闭并应用，再重新开启并应用以更新路径。

时钟和月历偏好保存在 `%LOCALAPPDATA%\Yxrl\settings.json`。天气缓存为同一目录的 `weather-cache.json`。当配置无法读取时，设置页显示路径与错误并保留原文件。试用版支持日期提醒。日程、待办、节日管理编辑器及软件设置的完整体验可在[交互原型](prototype/index.html)中查看。

0.2.1 会跟随任务栏收放，并复用已经识别的原时钟位置。首次启动时，Windows 展开系统任务栏后会识别一次原时间控件。自定义可试用上行 `HH:mm:ss ddd {节日}`、下行 `M月d日 {农历} 第{周数}周`，任务栏按空格优先折行，内容越长会使用越小的字号。

## 排查时钟覆盖与进程退出

在资源管理器地址栏输入 `%LOCALAPPDATA%\Yxrl\logs`，按修改时间打开最新的 `lifetime-会话编号.log`。每个 Windows 会话单独记录常驻主进程，文件达到 1 MiB 后在下一次写入时轮换，上一份保存在同名的 `.old` 文件中。

- 「启动」记录本地时间、进程号、启动方式和版本。每 5 分钟写一条「运行中」，用于确定最后一次确认进程仍在运行的时间。
- 「时钟连接」和「时钟恢复」记录定位到的任务栏、DPI 和时钟尺寸。「时钟定位失败」「时钟断开」「时钟位置占用」可区分控件缺失、尺寸异常、任务栏移除和第三方占用。定位成功后仍无法放置窗口时，查「时钟显示失败」。同一故障持续期间不会逐次写入相同原因。
- Windows 11 的分组按钮可能使用不同的 `SystemTray.OmniButton*` 类名。YXRL 通过按钮内的时间或日期控件确认位置。正常自动隐藏保留定位结果。展开后若暂时无法定位，先每隔 250 毫秒重试两次，仍失败则释放旧位置，每 2 秒重新检测。主任务栏重建、位置或 DPI 变化会立即触发检测。第三方时钟占用时直接让出位置。
- 「收到退出请求」区分用户点击退出、Windows 注销和关机或重启。「退出完成」记录原因、运行秒数与退出码。重复打开日历时，转交请求的临时进程单独结束，日志只跟踪常驻进程。
- 「未处理异常」记录异常来源、类型、错误码和方法调用栈。日志仅保存在本机，省略异常消息、源文件路径及个人事项内容。
- 如果重启日历后看到「上次运行缺少退出记录」，请查看前一条记录，必要时查看 `.old`。强制结束进程、突然断电或日志写入失败都可能留下这种情况。可结合对应时间段的事件查看器「Windows 日志 → 应用程序」进一步排查。

## 截图、贴图、录屏和翻译

按 **Ctrl+1** 冻结桌面。拖选矩形或点选窗口，拖动手柄调整边界。工具栏提供矩形、椭圆、箭头、线段、画笔、荧光笔、文字、序号和马赛克。按 Ctrl+Z 撤销、Ctrl+Y 重做、Enter 复制，或点「保存」导出原尺寸 PNG。

| 操作 | 默认快捷键 | 可以在哪里用 |
| --- | --- | --- |
| 开始截图 | Ctrl+1 | 桌面任意应用 |
| 快捷提取文字 | Ctrl+4 | 桌面任意应用。框选后按 Enter、双击或点「提取文字」直接离线 OCR |
| 钉住剪贴板内容 | Ctrl+2 | 桌面任意应用。图片优先，也可以钉住颜色值或纯文本 |
| 恢复关闭的贴图 | Ctrl+3 | 桌面任意应用。逐个恢复最近关闭的贴图（最多 10 张） |
| 暂停/继续录制 | 默认未设置（全局可绑定） | 录屏进行或暂停时，从任意应用切换暂停与继续；工具内按 `G` 也可直接切换 |
| 钉住当前截图 | Ctrl+T | 已选定的截图区域 |
| 录制屏幕 | G | 已选定的截图区域（录屏开始后再次触发可暂停/继续） |
| 滚动长截图 | L | 已选定的截图区域（长截图窗口内默认按下重置，或于「设置」关闭单键响应） |
| 添加连续序号 | Shift+4 | 截图选区或贴图标注模式 |
| 添加文字 | Shift+8 | 截图选区或贴图标注模式 |
| 提取文字 | Shift+C | 截图选区、贴图或长截图结果（`Shift+C` 直接离线 OCR） |
| 打开翻译 | Ctrl+Q | 截图选区或贴图 |
| 文档识别 | Shift+E | 截图选区或图片贴图，校对后可导出 Word |
| 图片转表格 | Shift+Q | 截图选区或图片贴图，逐格校对后可导出 Excel |
| 公式识别 | Shift+F | 截图选区或图片贴图，可校对并复制 LaTeX |

> 窗口内操作快捷键：边录边标绘制中支持 `1`–`6` 切换画笔/箭头/矩形/椭圆/荧光笔/序号、`Ctrl+Z`/`Ctrl+Y`/`Ctrl+Shift+Z` 撤销/重做/清空、`Esc`/右键退回鼠标穿透；录屏回放支持 `Space` 播放/暂停、`←`/`→` 步进（加 `Shift` 精调）、`Ctrl+C` 复制导出文件、`Ctrl+Shift+S` 快速保存、`Esc` 退出；长截图支持 `A` 自动滚动、`J` 裁顶/裁左、`K` 裁底/裁右、`E` 完成转贴图、`L` 清空重截、`Shift+C` 识别文字、`Ctrl+C` 复制、`Ctrl+S` 保存 PNG、`Ctrl+Shift+S` 快存（可在设置关闭单键 `A`/`J`/`K`/`L`/`E`）。

剪贴板同时提供 PNG 和 Windows 位图时，Ctrl+2 优先读取原始 PNG，贴图与导出均保留它的颜色和透明度。只有位图时也可钉住图片。

贴图可同时打开多张，拖动移动，滚轮缩放，空格切换标注，Esc 关闭当前图。月历底栏的「截图工具」也提供鼠标入口。到「设置 → 快捷键」（或月历「截图工具 → 快捷键设置」）可修改或逐项停用快捷键；到「设置 → 截图与录屏」关闭总开关会释放全局快捷键，并可配置录屏与长截图默认参数。点「应用设置」生效。

点「序号」后在画面依次单击，得到 1、2、3。选择已有编号可改数值或拖动，双击可写说明。点击「文字」后在画面放置文字，Enter 换行，Ctrl+Enter 提交，双击已有文字继续编辑。

长截图选中会滚动的内容后按 L。按纵向向下或横向向右滚动，保留两屏重叠，点「完成长截图」得到置顶长图。录屏从选区按 G 开始配置。停止后可回放、剪头尾、裁画面、调倍速，再另存 MP4、GIF 或 WebP。快速模式在录制前选路径，停止后直接保存 MP4。[截图和录屏操作](capture-recording.md)

录屏可开启摄像头叠加、鼠标点击和快捷键动画。系统声音、麦克风可同时录制，在「录屏回放 → 音轨与动画」各自调音量或静音。应用异常退出后，下次启动可恢复已封存片段。录制中未封存的结尾通常在三秒以内。

文字提取使用随 EXE 提供的中英文 PP-OCRv5 mobile 小模型。首次使用会在当前用户的 Yxrl 数据目录解包模型，可离线识别。点击「提取文字」（含 `Ctrl+4` 快捷提取文字与 `Shift+C`）后，识别完成会自动将原文复制到剪贴板，同时保留原图与可编辑原文供校对排版，马赛克区域在识别前会遮盖。

翻译内置 **Google 翻译（免费，默认）**、**微软 Bing 翻译（免费）**、**MyMemory（免费公开接口）** 三个免密钥免费接口，并保留 **自定义模型（OpenAI 兼容）** 配置（可选密钥存入当前用户的 Windows 凭据管理器）。点击截图或贴图的「翻译」（或按 `Ctrl+Q`）后，本机 OCR 识别完成会自动发起翻译，减少二次点击；也可在文字窗口行内切换翻译服务、选中局部文字或更换目标语言后按 `Ctrl+Enter` 重新翻译，或从月历的「截图工具 → 粘贴文字翻译」直接输入或粘贴原文。

「重新提取」只在本机更新原文并清空旧译文，不自动复制或发送。配置读取失败时，翻译与测试连接会暂停，仍可提取文字。录屏期间使用快捷提取文字不会暂停或恢复录制。

## 右键日期创建提醒

1. 在月历中右键目标日期，点「新建提醒…」。表单会带入该日期。
2. 填写标题、事项时间和提前分钟数，可以输入自定值。填 0 表示到点提醒。比如事项时间为 16:40，提前 30 分钟，表单会预览 16:10 弹框。
3. 保存后，日期格左下角会出现小圆点。右键同一天，进入「已有提醒」可以查看、改期或删除。

YXRL 在运行期间会按设定时间弹框，月历可以收起。同一时间到期的提醒会合并。睡眠期间或程序退出期间错过的提醒会在唤醒或重新启动 YXRL 后补发，已经提醒的记录会被记住。提醒数据保存在 `%LOCALAPPDATA%\Yxrl\reminders.json`。

在本机实测设定 16:12 的事项并提前 1 分钟，收起月历后于 16:11 弹框。关闭弹框后，从本地文件读回了送达收据，随后删除了测试提醒。

<img src="screens/windows-date-reminder.png" width="345" alt="Windows 月历收起后弹出的日期提醒，事项时间 16:12，提前 1 分钟">

## 选择任务栏时钟样式

2026 年 11 月 30 日，在 Windows 11、150% 缩放和自动隐藏任务栏下，通过临时更改当前用户的短日期格式测量原生时钟。Explorer 和正在运行的 YXRL 覆盖层都从 115 × 72 px 扩为 214 × 72 px，左侧相邻托盘按钮随布局左移 99 px。还原 `yyyy/M/d` 后复测，两者均恢复为 115 × 72 px，按钮也回到原位。短日期修改仅用于这次测量。

新版按 Explorer 给出的宽高重新排版，优先保留上下各一行，并从黑字和白字中选择对比度较高的一种。可在离线原型的「演示环境」切换窄宽度和加宽对照。[原型加宽图](prototype/screens/22-taskbar-wide.png)

0.2.0 的设置窗口可拖动、缩放和最大化。左侧选择「任务栏时钟」，右侧九张卡片分别显示名称和任务栏的完整上下两行。选中卡片有描边和对勾。缩窄窗口后，导航移到顶部，卡片按可用宽度重新排列。

- **示例日期**统一使用 2026 年 11 月 26 日 12:25:31。可以并排看到公历日期、农历十月十八、感恩节、距春节天数和第 48 周。天气卡使用已注明的深圳样例。
- **当前时间**使用电脑时间、自己启用的节日和所选城市的数据。底部的「实际时间预览」始终显示所选样式在本机此刻的两行内容。
- **自定义格式**支持直接编辑上下行。例如上行填 `HH:mm:ss`、下行填 `ddd {农历}`。「格式说明」可查字段及示例。输入有误时界面显示原因，修正后即可应用。
- 点「应用设置」保存并回到月历。「返回月历」或 Esc 可放弃本次调整。旧版保存的样式和自定义格式会自动读回。

<img src="screens/windows-clock-settings.png" width="730" alt="Windows 设置窗口中的九种双行时钟预设、示例日期切换和实际时间预览">

## 本机验收

当前试用包统一由 `scripts/publish.ps1` 输出到 `dist/win-x64/Yxrl.exe`。以下路径和大小记录的是各次验收当时的构建产物。

本轮基于 `a7d71fd` 优化「健康休息」配置页的桌面端（WPF）与离线原型布局，并以 `scripts/publish.ps1` 输出 `dist/win-x64/Yxrl.exe`（精确 `100,058,167` 字节，已正常停止旧实例 PID `59996`、发布后重新启动新实例 PID `44672`）：新建独立 `BreakSettingsPage` 替代原先五张碎卡片及 `WrapPanel` 定宽漂浮布局，改为与设置架构统一的**三卡对称布局**：① 顶部卡片集成总开关、实时节律摘要条（随普通/严格模式/关闭/校验异常切换语义色调与图标）及「经典护眼 10/30」「专注办公 20/60」「番茄节奏 25/50」三套预设芯片与「恢复默认」按钮；② 中部卡片以对称双列（`< 460` DIP 窄宽自动切为单列）展示短休息与长休息字段及单位对齐，开启严格模式自动禁用短/长休息延后字段；③ 底部卡片合并「严格模式（强制休息）」与「电脑空闲时暂停计时」及行内空闲阈值联动。离线原型同步重构 `docs/prototype/preferences.js`、`docs/prototype/model.js`（补全 `miniPostpone`/`longPostpone`）、`docs/prototype/app.js` 与 `docs/prototype/styles.css`。验证方面，最后一次代码定稿后：① Release `Yxrl.Checks --ocr --capture-ui --recording` 全数通过 exit 0（含新增 `BreakSettingsPage` 预设切换、严格模式禁用延后、空闲开关联动、非法整数校验及保存读回）；② Release `Yxrl.Checks --ocr --capture-windows --recording`（首次真机选区初始化出现瞬时 `Single` 未命中，复跑全数通过 exit 0：真实 UIA 选区 `509×134 px`、真实桌面实录 `544×170` `1.67 秒` 且暂停不入画、真实长截图拼接 `545×226`、真实 GDI OCR `545×170 px`、`DPI 144` 及全部健康休息与设置回归）；③ 逐张审阅 WPF 浅/深/窄窗（`810×712` 与 `520×712`）共 7 张 `RenderTargetBitmap` 离屏截图（发现并消除长休息提示行尾单字折行）；④ 离线原型通过 `node --check`（`model.js`/`preferences.js`/`app.js`）、`node --test`（5/5 通过）与无头 Edge 回归（0 报错，验证 `2026-11-26` 感恩节、`2026-10-10` 补班、三套预设与严格/空闲联动、预览弹窗并目测浅/深色渲染图），同步文档 [界面与交互](ui-interactions.md)。

本轮基于 `2efddf9` 将原「截图与翻译」设置拆分为**「截图与录屏」「翻译」「快捷键」**三个独立功能模块，并以 `scripts/publish.ps1` 输出 `dist/win-x64/Yxrl.exe`（精确 `100,041,783` 字节，已正常停止旧实例 PID `27664`、发布后重新启动新实例 PID `59996`）：桌面端抽离 `SettingsSection` 与公共样式辅助 `SettingsCards`，拆分出 `CaptureSettingsPage`（截图总开关、PP-OCRv5 离线说明、录屏参数与测试硬件加速、长截图设置）、`TranslationSettingsPage`（Ollama/OpenAI 预设、API 地址/模型/目标语言/凭据及可取消「测试连接」）与 `ShortcutSettingsPage`（停用总开关联动提示横幅、「全局快捷键」含 `PauseRecord` 与「工具内快捷键」分组、恢复默认及焦点失焦退出录入）；更新 `CalendarWindow`「截图工具」菜单直接定位「截图与录屏设置」「翻译设置」「快捷键设置」并将 `CaptureCommand` 由 `ContextIdle` 调整为 `Background` 派发以避免高负载延后、`App.xaml.cs` 中文字窗口「翻译设置」直达 `SettingsSection.Translation` 且启动热键冲突直达 `SettingsSection.Shortcuts`、`CaptureTools` 与 `TranslationService` 提示文案同步指向新模块；离线原型 `docs/prototype/` 同步拆分三页与侧栏入口，并重导干净无遮挡的 `docs/prototype/screens/15-capture-settings.png`（`926×780`）。验证方面，最后一次代码定稿后：① Release `Yxrl.Checks --ocr --capture-windows --recording`（真机已解锁桌面）全数通过 exit 0（含真实 UIA 选区 `509×134 px`、真实桌面实录 `544×170` `1.62 秒` 且暂停不入画、真实长截图拼接 `545×226`、真实 GDI 选区与 OCR `545×170 px`、`DPI 144`，以及三分页直达、跨页草稿保存读回、热键冲突与健康休息回归）；② Release `Yxrl.Checks --ocr --capture-ui --recording` 全数通过 exit 0；③ Light/Dark 离屏 `RenderTargetBitmap` 逐张审阅 `CaptureSettingsPage`、`TranslationSettingsPage` 与 `ShortcutSettingsPage` 共 6 张渲染图（8 项导航图标、`WarningFill` 横幅及对比度均清晰无截断）；④ 离线原型通过 `node --check`（`icons.js`/`views.js`/`app.js`/`capture.js`）、`node --test`（5/5 通过）与无头 Edge（`1130×780`，0 报错，验证 `2026-11-26` 感恩节、`2026-10-10` 补班、三页菜单直达、总开关停用联动横幅、`Ctrl+Enter` 翻译与置顶识别面板防误关）；并已同步 [截图、标注与录屏](capture-recording.md)、[模块配置](configuration.md)、[UI 规范](ui-spec.md)、[交互规范](interaction-spec.md) 与 [界面与交互](ui-interactions.md)。

本轮基于 `301b4c4` 完成「截图/贴图/识别/录屏/长截图」与「月历/日详情/提醒/设置」全链路交互深度优化，并以 `scripts/publish.ps1` 输出 `dist/win-x64/Yxrl.exe`（精确 `100,011,575` 字节，已正常停止旧实例 PID `1464`、发布后重新启动新实例 PID `27664`）：在截图与识别侧，`CaptureTools` 补全选区/录屏/长截图互斥与全局热键失败即刻提醒，`ShotWindow`/`ShotSurface` 优化画布文字内联编辑点击提交与样式同步、`Alt+Tab` 失焦复位放大镜、贴图浏览态 `Alt` 取色与 `C` 复制、`Shift+双击` 退缩略图、负 Y 屏悬浮穿透条适配与防闪烁、锁定手势一致性、自定义单键 `R` 优先级、`Esc` 先退贴图编辑及关闭恢复原尺寸，`TextToolWindow` 补 `Ctrl+Enter` 翻译、可取消翻译、空白点击清选区及窄窗防裁切，`RecognitionWindow` 新增「置顶」保护与 Mica 主题联动，`ValuePinWindow` 升级 Mica 圆角、整窗/色块点击分离与右键菜单；在录屏与长截图侧，补全快存预校验、倒计时取消退回就绪、`G` 键暂停、直存可取消、`CropOverlay`/`TrimRangeBar` `OnLostMouseCapture` 收尾与动态单帧间距、`ScrollWindow` 重截/切向确认及自动滚动防并发；在月历/详情/提醒/设置侧，`CalendarWindow` 支持截图/录屏前先隐藏冲刷 DWM、日期区滚轮翻月、右键实时刷新菜单与同进程弹窗悬停保护，`DayDetailWindow` 新增「当日提醒」展示/新建/点击编辑与方向键联动，`CaptureSettingsPage` 失焦退出录入与清除密钥联动禁用，`SettingsWindow`/`ReminderPopup`/`ReminderEditorWindow`/`ClockFormatGuide` 补齐入口返回控制、拖拽记忆、跨午夜顺延与主题同步。验证方面，最后一次代码修改后：① 离线原型通过 `node --check docs/prototype/capture.js`、`node --test`（5/5）与无头 Edge（`158.0.4370.45`）回归（验证 `2026-11-26` 感恩节、`2026-10-10` 补班、`Ctrl+Enter` 翻译与识别面板「置顶」保护，0 报错）；② `Yxrl.Checks --ocr --capture-ui --recording` 退出码 0（包含既有全套用例与新增 `VerifyOptimizedFlows`）；③ Light/Dark 离屏 `RenderTargetBitmap` 逐张审阅 `RecognitionWindow`、`ValuePinWindow`（颜色与文本）、`DayDetailWindow` 8 张渲染结果清晰无误；④ 运行 `--ocr --capture-windows --recording` 时所有非实屏项均输出通过，因本机当前 Windows 会话处于锁屏状态，在 `DesktopFrame.Freeze()` 报「Windows 桌面已锁定」，真实桌面 GDI 捕获与实录待解锁复验；并已同步 [截图、标注与录屏](capture-recording.md) 与 [UI 与交互](ui-interactions.md)。

本轮「连续截图/识别自动关闭未置顶旧识别会话框」基于 `2939dee` 修复并验收：在桌面端 `CaptureTools.CloseCaptureRecognitionWindows()` 中，于发起新一轮截图（`ShotAction.Start`/`Record`，关闭后刷新渲染并调用两次 `Native.FlushDwm()` 清理 DWM 残影再冻结桌面）、切换任意识别动作（`Ocr`/`Translate`/`Document`/`Table`/`Formula`）及长截图完成调用 OCR 前，自动关闭先前的未「置顶」截图识别窗口（`TextToolWindow { FromCapture: true, IsPinned: false }` 与 `RecognitionWindow`），同时保留用户点击「置顶」的结果对照窗及纯手工「粘贴文字翻译」窗口；离线原型 `docs/prototype/capture.js` 同步支持 `start()` 前自动关闭未置顶 `.shot-original` 识别面板、在识别文本框聚焦时响应 `Ctrl+1` 全局截图热键及 `Esc` 优先退出顶部 `editor` 选区而不误关已置顶面板。验证方面，最后一次代码修改后通过：① `Yxrl.Checks --ocr --capture-ui --recording` 与真机桌面 `Yxrl.Checks --ocr --capture-windows --recording`（均 exit 0，`VerifyRecognitionAutoClose` 覆盖连续 OCR/文档切换、置顶保留与取消置顶清理、`ShotAction.Start` 自动关窗与保留纯手工翻译窗）；② `node --check docs/prototype/capture.js`、`node --test`（5/5 通过）与无头 Edge 自动关窗回归（覆盖 `2026-11-26` 感恩节、`2026-10-10` 补班与 `Ctrl+1`/`Esc`/置顶场景且 0 错误）；③ 已通过 `scripts/publish.ps1` 完成单文件发布至 `dist/win-x64/Yxrl.exe`（精确 `99,989,047` 字节，已退出旧 PID `40016` 原地刷新并重新启动运行）；同步文档 [截图、标注与录屏](capture-recording.md)。

本轮「对照 PixPin 进一步深度优化录屏与长截图」基于 `6869e40` 完成 `dist/win-x64/Yxrl.exe`（`99,972,663` 字节）单文件发布与全套验收：新增全局「暂停/继续录制」快捷键（`ShotAction.PauseRecord`，及录制中按 `G` 切换暂停/继续）、设置页「录屏与长截图」配置卡片与「测试硬件加速」（`Mp4Writer.TestHardwareAcceleration` Media Foundation MFT 枚举加 64×64 探测编码）及 10 项 `RecordingPreferences` / 2 项 `LongShotPreferences` 校验持久化；录屏引擎新增同画质全长无特效零重编码直通与无损视频直通+AAC 双轨混音重封装（`TryRemuxWithAudio`）、`RecordingCamera.OverlayFrame` 顺时针 90°/180°/270° 旋转与无/细/中/粗多色边框、按导出倍速校准的进度叠加（`ProgressStyleOptions`）；键鼠动效升级 `RecordingInput.Classify` 细粒度分类与控制条/批注窗事件过滤、左/右/中/滚轮与「防叠圈」（`SimplifyMouse`）、修饰键/其他键/组合键/字符键（`MaxCharMerge` 连写合并）、多胶囊队列历史（`MaxKeyHistory`/`KeyDisplaySeconds`）与按输出裁剪框底边重居中绘制；控制条与标注层升级「录制中隐藏控制条」（系统排除捕获）、开始录制自动收起参数卡、极速模式自动禁用键鼠动效、6 工具（追加椭圆/荧光笔、`1`–`6` 快捷键）、三档线宽、`Redo()`（`Ctrl+Y`）与序号拖箭头、`Esc` 切回穿透；回放升级单击剪辑轨道跳转、裁剪框整体平移及实时尺寸角标与输出摘要、GIF/WebP 自动循环预览、`Space`/`←`/`→` 播放操控；长截图 `ScrollStitch` 上限扩展至 30,000 px（29,000 px 预警），新增反向回滚识别与自动截断（`Rewound`/`Trimmed`）、`CropHead`/`CropTail` 手动裁剪、绿色实时预览视野框（离屏视觉检查发现并修复了 `ScrollWindow` 中 `previewStage` 左偏导致绿框未严密贴图的问题）、`J`/`K`/`L`/`E`/OCR（`Shift+C`）/快存（`Ctrl+Shift+S`）操作。验证方面，最后一次代码修改后在 Windows 11 25H2（DPI 144，当前已解锁桌面，保留运行中独立目录 `dist/win-x64-recognition/Yxrl.exe` PID `13552` 未动）分别通过：① `Yxrl.Checks --ocr --capture-ui --recording`（exit 0，完整覆盖以上新特性单测与离屏 UI 校验及 `ShotHotkeys` 全局 `PauseRecord` 注册释放）；② 浅/深色离屏 `RenderTargetBitmap` 逐窗审阅与 `ScrollWindow` 绿框对齐修正；③ `Yxrl.Checks --ocr --capture-windows --recording` 真实桌面验收（首次试跑曾因瞬时桌面边角遮挡失败，复跑全数通过 exit 0：真实 UIA 控件选区 `509×134 px`、真实桌面实录 `544×170` `1.58 秒` 且参数卡自动收起及暂停未入画、真实长截图拼接 `545×226` 回到置顶贴图、真实 GDI 选区与本地 OCR `545×170 px`）；④ 离线原型通过 `node --check docs/prototype/capture.js`、`node --test`（5/5 通过）与无头 Edge 纯离线脚本（0 错误，覆盖 `2026-11-26` 感恩节与 `2026-10-10` 补班及重导 `15-capture-settings.png`/`17-recording.png`/`18-recording-preview.png`/`19-scroll.png`）；并同步 [截图、标注与录屏](capture-recording.md)、[功能配置与本地数据](configuration.md)。

本轮「对照 PixPin 优化录屏与长截图功能」基于 `f8e83c8` 完成 `dist/win-x64/Yxrl.exe`（`99,906,103` 字节）单文件发布与多项验证：在录制与回放核心新增三档导出画质（`轻量`/`标准`/`高清`）与码率分档、Media Foundation `HardwareAcceleration` 开关及软件回退、`RecordingProgressStyle`（底部进度条/计时/倒计时）渲染与烧录、`0.2×–2.0×` 倍速、摄像头水平镜像（默认开启）与小/中/大尺寸、录屏中「重录」、可进入画面的置顶透明「边录边标」批注层（`RecordingAnnotationOverlay`：默认鼠标穿透、切换绘制画笔/箭头/矩形/序号与四色、撤销清空）、快速录制画质与可选「直接存至视频目录」（`UniqueQuickSavePath` 防重名）、「音轨、动效与导出选项」中的双滑块可视剪辑 `TrimRangeBar`、四边/四角拖拽 `CropOverlay`、「快存」（`Ctrl+Shift+S`）/「复制文件」（`FileDropList`）/「打开位置」/「导出后关闭」，以及 `ScrollWindow` `Scrolling` 录制选区框、`A` 键/按钮「自动滚动」、`清空重截` 与直接 `复制`/`保存`，并修复 `RecordingWindow.ChooseCamera()` 跨线程更新 UI、`RecordingWindow` 模式下拉框宽度裁切及原型 `data-shot="video-annotate"` 重复选择器问题。验证方面，最后一次代码修改后在当前会话运行 `Yxrl.Checks --ocr --capture-ui --recording` 全数通过 0 警告 0 错误（覆盖 H.264/AAC 0.2× 慢放、三档码率、带底部进度条裁剪 MP4/WebP 像素读回、`RecordingProgressPainter`、`RecordingCamera.OverlayFrame` 镜像与尺寸、`UniqueQuickSavePath`、`RecordingWindow` 控件与摄像头开关、`RecordingAnnotationOverlay` 穿透样式 `WS_EX_TRANSPARENT` 与笔画撤销清空、`RecordingRegionFrame.Scrolling`，以及任务栏/月历/提醒/OCR/Word 与 Excel/公开样例 560×130/天气/离线历法）；离屏 `RenderTargetBitmap` 逐张对比 Light/Dark 下的 `RecordingWindow`（准备态含摄像头与快速模式展开、录制中含批注工具条）、`RecordingPreview` 与 `ScrollWindow` 并复查通过；离线原型通过 `node --check docs/prototype/capture.js`、`node --test`（5/5）及无头 Edge 重导 `17-recording.png`/`18-recording-preview.png`/`19-scroll.png`（含 `2026-11-26` 感恩节与 `2026-10-10` 补班）且 0 报错；文档已同步至 [截图、标注与录屏](capture-recording.md)。因当前会话检测到 `LogonUI` 处于锁屏状态，解锁桌面后的实屏 GDI 捕获、实时边录边标画面合成及 `AutoScroll` 滚轮拼接（`--capture-windows`）待桌面解锁后复验；原有后台实例 `dist/win-x64-0.5.0/Yxrl.exe` 保持运行。

本轮「全局 UI 色调质感与窗口交互优化」基于 `2586ae2` 完成 `dist/win-x64/Yxrl.exe`（`99,854,903` 字节）单文件发布与多项验证：升级 `Theme.cs` 与 `App.xaml` 全局冷瓷蓝 / 深海钴蓝配色及渐变主按钮、`DangerButton`、`GroupCard`、`Slider`、`Expander`、`ToolTip`、`ListBoxItem` 与 Fluent `DatePicker` 模板，重构 `RecordingWindow`、`RecordingPreview`、`RecordingTrackView`、`ScrollWindow` 与 `RecordingRecoveryWindow` 的 Mica 分层卡片并在 `CaptureTools.RefreshTheme()` 中同步联动，增强 `CalendarWindow`、`DayDetailWindow`、`ReminderEditorWindow`、`ReminderPopup` 与 `ClockFormatGuide` 的细节动效、阴影与窗口尺寸/图标。验证方面，在当前会话运行 `./.tools/dotnet/dotnet.exe run --project tests/Yxrl.Checks -c Release ... -- --ocr --capture-ui --recording` 全部 11 项通过（涵盖任务栏收放、月历离开计时、日期提醒、随包 OCR、Word/Excel/颜色值高级识别、H.264/AAC/GIF/WebP 录屏编解码与恢复、动态 `App.xaml` 资源加载、公开样例选区贴图 560×130 与天气/离线历法）；离屏 `RenderTargetBitmap`（144 DPI）逐张对比检查上述 9 个 WPF 窗口的浅/深色渲染效果并修正深色 `DatePicker` 内框、禁用主按钮对比度、`DayDetailWindow` 默认宽高及 `ReminderPopup`/`ClockFormatGuide` 高度后复查通过；离线原型通过 `node --check docs/prototype/capture.js`、`node --test`（5/5）及无头 Edge 重导 10 张截图（含 `2026-11-26` 感恩节与 `2026-10-10` 补班回归）且 0 报错。此前同版 UI 改动在未锁屏桌面（基于 `a04a434` 隔离 worktree）亦通过了完整 `--ocr --capture-ui --capture-windows --recording` 真机验证（`545×170 px` 真实 GDI 桌面 OCR、`544×170` 1.62 秒实录与 `545×226` 长截图拼接）；合入 `2586ae2` 时当前会话处于锁屏状态，合入后的真实桌面窗复验待解锁进行。

本轮「截图与翻译 UI 优化及 YXRL Logo 设计集成」在 Windows 11 25H2 x64（150% 缩放，DPI 144）完成 `dist/win-x64/Yxrl.exe`（`99,747,383` 字节）单文件发布与全套验收：完成 [YXRL 图标](assets/yxrl-logo.svg) 及 7 帧透明 PNG-in-ICO（`src/Yxrl/app.ico`，`60,408` 字节，16/24 px 使用光学简化轮廓）制作，已通过 `Resource` 与 `Theme.AppIcon` 接入桌面各主/功能窗口，在设置「关于」页放置 `56×56` 原生 WPF 矢量 Logo 与 `v0.5.0` 徽章，同步更新离线原型 Favicon、侧栏标志及 [项目说明](README.md)，并从发布的 `Yxrl.exe` 用 `ExtractAssociatedIcon` 读回确认已内嵌新图标；桌面与原型侧同步完成 `CaptureSettingsPage`、`TextToolWindow`（修复纯文本模式右侧列行号塌陷）、`ShotWindow` 矢量工具栏与 `ShotSurface` 圆形控制点升级。实测结果方面，`Yxrl.Checks --ocr --capture-ui --recording` 与已解锁桌面（`3072×1920`）下临时退出原后台实例后的 `Yxrl.Checks --ocr --capture-windows --recording` 全数通过（覆盖 `545×170 px` 真实 GDI 桌面 OCR 与贴图、`544×170` 桌面 1.62 秒 H.264/AAC 实录与暂停隔离、`545×226` 长截图拼接、`RecordingRegionFrame` 与月历截图/翻译菜单；首个 `--capture-windows` 试跑曾因活动桌面窗口短时遮挡测试窗失败，复跑通过），离屏 `RenderTargetBitmap` 逐张审查 `CaptureSettingsPage`、「关于」矢量 Logo、OCR 双栏与纯文本翻译窗及 `ShotWindow` 工具栏均渲染清晰，无头 Edge 与 `node --test`（5/5 通过）重导 `12`–`16` 号原型截图并回归 `2026-11-26` 感恩节与 `2026-10-10` 补班且 0 报错；测试结束后已恢复原 `dist/win-x64-0.5.0/Yxrl.exe` 运行。

本轮「录制范围框」更新完成 `dist/win-x64/Yxrl.exe`（`99,574,327` 字节）单文件发布与多项实测校验：`RecordingRegionFrame` 真实 WPF 透明置顶窗口在 Windows 11 实机上确认已生效 `WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE` 与 DWM `WDA_EXCLUDEFROMCAPTURE`（`CaptureExcluded == true`），`CalculateBounds` 四场景外扩/钳位逻辑、`Countdown`/`Live`/`Paused`/`Ready` 状态切换、控制窗退出同步销毁零残留及 `RenderTargetBitmap` 离屏红色边界与中心全透明检查全部通过；`RecordingChecks` H.264/AAC/GIF/WebP 编码与中断恢复及无头 Edge 离线原型（`ready`/`live`/`paused`/回放隐藏及导出 `17-recording.png`，`2026-11-26` 感恩节、`2026-10-10` 补班）零报错通过。因验证末尾 Windows 会话处于锁屏状态，解锁后的真实 GDI 桌面实录叠加 `WDA_EXCLUDEFROMCAPTURE` 边角无污染像素回读（`--ocr --capture-windows --recording`）待桌面解锁后复验。

本轮截图、贴图与 OCR 交互完善在 Windows 11 25H2 x64（150% 缩放，DPI 144）完成单文件 `dist/win-x64/Yxrl.exe`（`99,568,695` 字节）真机复验：启动 `--settings` 打开 Mica「截图与翻译」页，分组卡片、「全局」/「工具内」范围徽章、`Ctrl+3` 恢复贴图快捷键及「测试连接」按钮渲染与 UIA 校验通过；在真实桌面及微软拼音环境下，按下全局热键 `Ctrl+2` 从剪贴板钉住「YXRL 桌面贴图」（无虚线焦点框），`Shift+C` 唤起随包 PP-OCRv5「YXRL 提取文字」窗口并读回「项目会议 14:30 / Room B · Design review / YXRL Real Desktop Pin & OCR」与左图包围盒标注，关闭后按 `Ctrl+3` 恢复已关闭贴图，`Ctrl+1` 框选真实屏幕 `560 × 260 px` 并显示 `SurfaceGlass` 玻璃工具栏。`Yxrl.Checks --ocr --capture-windows` 在真实 GDI 桌面（`545 × 170 px`）全数通过，`node --test` 与无头 Edge 离线原型（含 `2026-11-26` 感恩节、`2026-10-10` 补班与导出图 12–16）零报错通过。

0.5.0 在 Windows 桌面同时录制系统声音和麦克风阵列，分别试验混音、系统声音 35% 且麦克风静音、麦克风 45% 且系统声音静音。三份 584 × 286 的 H.264/AAC MP4 均在 Windows 播放到结束，解码后的两路增益与所选音量一致。摄像头实机读帧并合成通过。中断验收在第二段写入时直接退出测试进程，随后从第一段读回 72 帧。

0.4.0 在 Windows 桌面捕获公开测试窗口，读回 544 × 170 的 MP4、暂停前后的画面和系统测试音。原生保存对话框的快速 MP4 直存通过，长截图把 545 × 170 的窗口拼成 545 × 226 的置顶长图。编码回归覆盖裁画面、倍速以及 GIF、WebP 的帧数和尺寸。

0.3.0 在 Windows 11 25H2 x64 上验证了月历的截图工具菜单、设置改键与停用、全局热键冲突回滚、原像素 PNG 回读，以及选区、置顶贴图和文字窗口。给 WPF 选区输入 560 × 130 的公开样例，随包 OCR 读出「项目会议 14:30」和「Room B Design review」。对 1314 × 1089 的 PixPin 参考图，OCR 返回 483 个字符，包含 screenshot 和 toolbar。临时本机 Qwen2.5-0.5B-Instruct 实际收到选中的英文句子，返回「会议从下午2点开始。」。11 月 26 日的感恩节、10 月 10 日的补班和离线原型回归均通过。

发布目录内只有 Yxrl.exe。单文件从该目录启动并向已有实例转交设置请求，退出码为 0。从该 EXE 取出的应用、模型和推理库也在干净的临时目录通过了上述 OCR 和翻译用例。

本次 Windows 会话锁屏，真实桌面取像、从系统剪贴板钉图和实际按下全局快捷键仍待解锁复验。负坐标和 100%／150% 缩放下的选区像素尺寸已用自动化用例验证，当前会话只枚举到一台显示器。

0.2.7 用 Windows 最大化测试窗口复现了未固定月历被遮挡的问题。修复后，月历和日详情在测试窗口前方显示，取消固定后仍可操作，点击外部可一起收起。

本轮样式优化在 Windows 11 25H2、150% 缩放下完成真机复验：`CalendarWindow` 与 `DayDetailWindow` 启用 DWM Acrylic 与圆角玻璃质感且顶部无白条残留，`SettingsWindow` 启用 Mica 标题栏与侧栏分段卡片。月历右上角玻璃天气卡展示日落动态图标与「武汉 16° 晴 · AQI 130 · 16:45」，全部桌面界面已移除天气与城市数据源署名；点击天气卡直接打开设置并定位到「城市与天气」。月历与左侧日详情验证 `2026-11-26` 显示感恩节、`2026-10-10` 保留补班「班」标记，任务栏时钟样式页通过 `tests/check-clock-gallery.ps1` 全部 9 张样式卡无障碍检查。

0.2.6 在 150% 缩放下实测任务栏点击、日详情停留和移出收起。鼠标停在左侧日详情 5.2 秒，两窗继续显示，移出后约 5.04 秒一起收起。窗口测试用实际 WPF 控件验证图钉改变 Windows 置顶层级，以及窗口刚显示便能处理窗外点击。

0.2.5 在 Windows 11 25H2、150% 缩放下验证了月历的晴天、日出、日落、晴夜和降雨。雨滴随时间移动，收起月历后动画停止。最小尺寸下，天气和右侧的小字署名仍可阅读。主源和备用源均返回了可用的深圳日出、日落字段。

0.2.3 在 Windows 11 25H2、150% 缩放下验证了左侧详情。点 11 月 26 日显示感恩节，再点 26 日只收起详情。点另一天直接切换，10 月 10 日保留补班标记。两窗之间切换焦点时保持展开，焦点移出后一起收起。拖动月历边缘时详情跟随，窄工作区也能并排显示。

0.2.2 在 Windows 11 25H2、150% 缩放下检查了月历的四边和四角、工作区边界和重新打开后的尺寸。月历从默认 612 × 837 物理像素放大到 810 × 1095，也可缩到 510 × 675。最小尺寸下，六周日期、天气两行、来源及底部详情均在月历内显示。日详情与 2026 年 11 月 26 日的感恩节、10 月 10 日的补班标记一并回归。

0.2.1 在 Windows 11 25H2、150% 缩放、任务栏自动隐藏的环境下实测。鼠标停在原时钟左侧 134 像素处，两次收放均复用同一覆盖窗口，在系统任务栏停止移动后分别用 31 毫秒和 45 毫秒贴合原位。随后实际左键点击原位置，月历正常打开和收起。下图取自发布版在 115 × 72 像素内显示「节日节气」的效果。

<img src="screens/windows-clock-wrapped.png" width="115" alt="原位时钟同时显示秒数、星期、感恩节和农历">

Windows 11 25H2 x64（26200.7840），屏幕缩放 150%，任务栏自动隐藏。展开后，Explorer 的原时钟和 YXRL 窗口均位于物理像素 `(2939, 1848)`，宽 115、高 72。悬停保持收起，真实左键打开月历，再点收起。右键出现 Windows 的「调整日期和时间」「通知设置」，点击旁边的系统图标仍由 Windows 处理。

<img src="screens/windows-clock.png" width="90" alt="实机任务栏原位置的两行时钟">　<img src="screens/windows-month.png" width="330" alt="点击真实任务栏时间打开的 2026 年 11 月月历">

0.2.0 的发布 EXE 已在同机复测。实际左键点击原时钟中央 `(2996, 1884)` 打开月历，再通过齿轮打开独立设置。Windows 辅助功能树逐张读回了九组上下行。切到「当前时间」后秒数推进，再次启动 EXE 保留同一窗口和预览模式。「格式说明」、返回月历和重新进入设置均已验证。上方设置截图取自这个运行中的发布包。

在 0.1.0 的原位时钟验收中，查看了 11 月 26 日的感恩节、农历十月十八，以及 10 月 10 日的补班标记。将下行改为 `ddd {农历}`，退出进程后重新启动，预览读回「周四 十月十八」。当次验收结束后恢复了原先运行的优效，并确认两者同时启动时 YXRL 会提示原时间位置已被占用。

2026 年 11 月 26 日，在隔离的 Windows 设置窗口输入「深圳市」，选择「深圳 · 广东 中国」并应用直连。月历先显示 14:45 的阴、21°，随后显示 14:00 的美标 AQI 119。独立联网检查也从新建的服务实例读回了同一城市的缓存。另一次只让测试进程的主天气源连接失败，Visual Crossing 实际返回了 14:39 的多云、19° 和美标 AQI 120。

## 从源码生成同样的单文件

1. 取 `global.json` 指定的微软 .NET 10 SDK 的 **Windows x64 Binaries (zip)**。解包到仓库 `.tools/dotnet`，使其中直接包含 `dotnet.exe`。下载来源为[微软 .NET 10 下载页](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)。
2. 在仓库根目录运行下列 PowerShell 命令。发布脚本按 NuGet 锁文件还原，生成自包含单文件。

```powershell
.\.tools\dotnet\dotnet.exe --version
.\scripts\publish.ps1
.\dist\win-x64\Yxrl.exe
```

开发者可单独运行历法、配置及双行格式回归。最后一条命令读取当前桌面已展开的原生时钟边界，供适配不同 Windows 构建时使用。

```powershell
.\.tools\dotnet\dotnet.exe run --project tests/Yxrl.Checks -c Release
.\.tools\dotnet\dotnet.exe run --project tests/Yxrl.Checks -c Release -- --ocr --capture-ui
.\.tools\dotnet\dotnet.exe run --project tests/Yxrl.Checks -c Release -- --capture-windows
.\.tools\dotnet\dotnet.exe run --project tests/Yxrl.Checks -c Release -- --recording
.\.tools\dotnet\dotnet.exe run --project tests/Yxrl.Checks -c Release -- --recording --capture-windows
.\.tools\dotnet\dotnet.exe run --project tests/Yxrl.Checks -c Release -- --weather --direct
node --test docs/prototype/tests/week-range.test.cjs tests/catalog-parity.test.cjs
.\.tools\dotnet\dotnet.exe run --project tests/Yxrl.Checks -c Release -- --taskbar
```

设置中的「开源许可」可查看历法库、OCR 模型和推理组件、图像处理库、.NET 运行时及 WPF 的随包许可。

检验双行样式时，先打开桌面版「任务栏时钟」设置，再运行 `./tests/check-clock-gallery.ps1`。脚本从 Windows 辅助功能树读取九张卡片，列出各自实际显示的上下行。
