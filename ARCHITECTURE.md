# Windows + macOS 架构与安全边界

macOS 文件目标选择由 ActionDispatcher 保持选择状态，关闭或取消原生选择框时先通知 SearchPanelController 恢复面板焦点，再释放失焦保护。迟到的失焦通知不隐藏已经重新成为 key window 的面板；文件传输本身继续由后台服务执行。进度容器保留子控件的独立无障碍名称；传输结束后重新查询当前目录，移除已经移动的旧路径。回归用注入目录选择器覆盖取消与确认两条路径，不打开真实选择框或触碰用户数据。

## 定位

YTools 是个人使用的双端原生工具，不再是通用插件平台。Windows 与 macOS 实现都在本仓库主动维护并独立验证。功能以源码级“工具模块”编译进应用，由宿主统一负责窗口、列表、键盘导航和动作执行。

应用入口直接创建 WPF `Application` 并交给 `MainController` 管理。启动器与剪贴板面板是无边框、透明背景、置顶的自绘窗口；设置是标准窗口；托盘图标提供与 macOS 菜单栏等价的操作入口。

```text
LauncherWindow / ClipboardWindow（WPF）
      │
LauncherModel（查询状态、排序、选择、缓冲、预览）
 ├─ SearchCoordinator（应用索引、文件导航、内置与个人模块并发调度）
 ├─ FileSearchService（Everything 引擎 → 内置文件名扫描回退）
 ├─ ResultAggregator（合并、排序与隐私化使用学习）
 ├─ ActionMenuController / ActionRegistry（类型化动作菜单）
 ├─ FileBufferStore（文件缓冲）
 ├─ IYToolsModule（内置与个人源码模块统一异步契约）
 └─ ActionDispatcher（有限动作词汇）
       └─ 文件复制/移动、回收站、资源管理器、系统设置 URI

Core（纯逻辑、可测试）
 ├─ ExpressionCalculator
 ├─ PanelCommandRouter
 └─ SearchTextNormalizer（TinyPinyin 拼音、首字母、缩写、模糊分）

ModuleKit（无 UI 的公共边界）
 ├─ IYToolsModule / ModuleDescriptor
 ├─ LauncherResult / 有限 ResultAction
 └─ ModuleResultPolicy（能力、路径、数量与分数校验）

加密数据层
 ├─ DpapiKeyAccessor（DPAPI 当前用户保护 32 字节随机密钥）
 ├─ AesGcmBox（AES-256-GCM：nonce + 密文 + tag）
 ├─ SecureCodableStore（Snippets / 最近文档）
 ├─ ClipboardHistoryStore（增量清单 + 独立记录与缩略图密文）
 ├─ ClipboardPersistenceService（串行化 + 修订号防旧快照覆盖）
 ├─ ClipboardCloudSyncService（可选坚果云 WebDAV，每条变更加密、每设备轻量标记）
 ├─ AITranslationService（双端，可选 AI 翻译；用户配置的 HTTPS 接口，无重定向/Cookie）
 ├─ PasteService（双端，记住前台应用/窗口，按键发送前检查目标和剪贴板版本）
 └─ UsageRankingStore（仅存 SHA-256 哈希）
```

模块只返回 `LauncherResult` 数据。内置模块与个人模块都由 `SearchCoordinator` 并发执行，并统一经过 `ModuleResultPolicy` 的描述符、字段长度、分数、能力与动作校验。复制、打开应用等副作用由宿主根据有限的 `ResultAction` 执行，避免向模块暴露一个包罗万象的全局 API。该策略不是进程、文件系统或网络沙箱：源码模块与宿主同进程、同用户权限运行，只有审查并重新编译后才可加入。

## 平台映射（macOS → Windows）

| macOS 原实现 | Windows 实现 |
|---|---|
| Carbon `RegisterEventHotKey` | Win32 `RegisterHotKey` + 隐藏消息窗口 |
| `NSPasteboard` 轮询 | `AddClipboardFormatListener` + 序列号轮询回退 |
| Keychain（Security） | DPAPI `ProtectedData`（CurrentUser） |
| ServiceManagement 登录启动 | HKCU `...\CurrentVersion\Run` 固定值 |
| Spotlight `NSMetadataQuery` | Everything `WM_COPYDATA` 本机 IPC（可选）+ 后台文件名扫描 |
| `/Applications` 应用扫描 | 开始菜单可启动入口（IShellLink）+ WindowsApps 别名 + AppsFolder（IApplicationActivationManager）+ 用户选择的本机自定义应用 |
| `NSWorkspace` 打开/显示 | `Process.Start`（ShellExecute）与 `explorer.exe /select` |
| Quick Look | 内置预览面板（图片/文本/元信息） |
| 系统词典 `DCSCopyTextDefinition` | 离线 CC-CEDICT 索引 |
| `NSSpellChecker` | WeCantSpell.Hunspell + en_US 词库 |
| Finder 清空废纸篓 Apple Event | `SHEmptyRecycleBin`（二次确认） |
| `/usr/bin/pmset displaysleepnow` | `SendMessage` `SC_MONITORPOWER` |
| 系统设置面板 URI | `ms-settings:` URI |
| `CGEvent` ⌘V + `NSRunningApplication.activate` | `SetForegroundWindow` + `SendInput` Ctrl+V（固定按键） |
| `URLSession`（ephemeral，无重定向） | `HttpClient` + `SocketsHttpHandler`（无重定向、无 Cookie） |

## 性能与响应性契约

- 文本输入热路径只能更新轻量状态、取消任务和推进请求代次；不得同步扫描磁盘、加密或全量过滤。
- 两端的普通本地模块（应用、计算、工具）每次按键立即搜索，无防抖；输入期间保留上一批结果、新结果到达时原地替换，到达前这些行不响应操作，此时按回车会在首批结果到达后激活首项，转圈/进度条延迟 400ms 才出现；用户配置的 50–400ms 输入停止窗口只用于文件搜索与剪贴板历史；每次输入都会取消旧代次，回调即使已经投递到 UI 队列也会在执行前复查取消状态。文件搜索额外等待至少 300ms 的稳定窗口。
- 空查询直接重置内存状态；后台请求同时使用请求代次、`CancellationToken` 与查询文本校验，迟到结果不能覆盖新查询。
- 面板高度只随结果数量、pending、动作菜单和样式变化；连续输入时保持输入行高度，最终查询完成后一次性展开。
- 剪贴板查询使用完整内存快照筛选并统计全部匹配数，首批发布 100 条，加载更多每次增加 100 条；切换关键词/类型/固定筛选重置分页。后台结果在 UI 线程复查修订号，加载更多保留选中条目身份，持久化仍保留完整加密历史。
- 搜索协调器逐模块发布累计的已校验结果，后台完成与文件搜索各自维护 pending 状态；每次 UI 发布检查查询和代次。`SearchPresentationState` 保留本轮与连续输入之间的最大结果区高度（3–6 行），清空查询才复位；用户选择/预览/动作菜单后按 ID 保留目标，否则允许更高排名结果成为默认项。
- 边界必须明确：模块最多返回 40 条、文件搜索最多 100 条、应用结果最多 12 条。
- 自定义应用只在路径集合变化时规范化并构建内存条目；普通按键搜索直接复用快照，不扫描自定义目录，也不新增文件监视器。Windows 限定本机 `.exe`/`.lnk`/`.appref-ms`，macOS 限定解析符号链接后仍为有效 bundle 的绝对 `.app`。
- 两端的使用学习只持久化结果 ID/查询的 SHA-256 哈希、计数和时间；排序依次考虑基础匹配、频率/新近度/查询记忆、应用启动次数同分项和本地化标题。macOS 的排名写盘通过串行后台队列完成，不占用 MainActor 输入/激活路径。
- macOS 的固定索引根包括系统 Cryptex 的 Applications：Safari 的公开链接被系统标记为隐藏，从真实系统根扫描；普通目录仍跳过隐藏项与 bundle 后代。
- 应用目录发生变化时，macOS 首次准备会建立完整快照；后续失效或 5 分钟刷新只排队后台扫描，当前搜索继续使用旧快照，并用 generation 防止扫描期间的新变化被误清除。

- Snippets 与最近文档通过有序后台写入器加载/保存；加载期间的修改先合并再提交，旧完成回调不得回滚当前状态，退出时等待这两个存储的已排队写入。Swift 保存任务显式等待前序任务，不依赖 actor 的消息调度顺序。
- 剪贴板正常退出先停止捕获与周期同步，再等待捕获处理、历史密文、收件确认和待发送事件的本机保存。待发送事件入队不等待网络事务门；自动上传合并重复请求，网络上传不阻塞退出。macOS 通过 `applicationShouldTerminate` 延迟退出，Windows 托盘退出保持 Dispatcher 运行至本机任务完成，保险库线程释放时排空已派发工作。
- `SettingsSearchCatalog` 位于两端 Core，提供分类关键词、38 个具体设置目标、多词匹配与同步术语；原生设置 UI 将目标 ID 映射到真实控件，负责滚动、聚焦与高亮，版本来自应用包或程序集元数据。
- Windows 内置文件索引保留旧可用快照；首次构建完成通知当前查询，成功快照超过 2 分钟后在下一次搜索触发后台刷新。单目录枚举失败不终止整个扫描。
- 双端文件复制/移动由后台传输服务处理，UI 只发布节流的 `FileTransferProgress` 和取消请求。扫描源项目后按 256 KiB 分块写入同目标目录内的独有临时项目；校验源大小/时间及目录项目集合，保留元数据，再以拒绝覆盖的重命名提交。macOS 使用真实路径统一 `/var` 与 `/private/var`，`renamex_np(RENAME_EXCL)` 提交并通过 `COPYFILE_METADATA` 保留扩展属性/资源叉/ACL；Windows 使用 `LocalPathPolicy` 并拒绝 reparse point，保留基本属性与时间。同盘移动直接重命名；跨盘移动先复制提交，再删除源。取消边界在提交前，提交后保留完整目标；源删除失败可能同时留下源和完整目标，应依据错误处理。正常退出等待传输；Windows 回收站 COM 使用专用 STA 线程。
- `ClipboardPreviewController` 独立管理选择、可见性、取消和发布代次；原图读取与最长边 1024px 解码在后台进行，原尺寸单独展示，不以历史缩略图替代缺失原件。全文与路径预览可选择、换行滚动；Esc 优先关闭预览。
- macOS 设置搜索栏位于滚动区域之外，窗口内容与原生标题栏分离；分类切换返回内容顶部。`NativeEditingMenu` 使用固定 Cocoa 编辑选择器，撤销/重做交给当前编辑器的 `UndoManager`；录制中的 `RecorderView` 优先接收按键，不被设置快捷键或主菜单抢走，并公开无障碍角色、名称和当前值。
- Windows 偏好捕获不可变快照，200ms 合并后交给 `PreferencePersistenceService` 串行序列化、flush 和原子替换；关闭设置和正常退出排空。读取失败/较新 schema 锁定写入，显式恢复默认值才备份原件并解锁；保存失败在设置中可见。
- 同步使用 Core `CloudBatchBudget`：上传 50 条、拉取 200 条、16 MiB 的单批上限；拉取预留单条最大 8 MiB 的预算，避免超过批次字节上限。发布 head 只包含本批已上传连续序号；outbox 保留剩余变更，inbox 持久化后才推进游标，历史提交成功才确认和调度下一批。恢复持久化 inbox 后继续检查远端，错误停止追赶并保留重试状态。
- `LocalDiagnosticReport` 仅接受固定平台/搜索引擎枚举、计数、健康布尔值与经过验证的版本（含坚果云同步与 AI 翻译开关布尔状态）；不接收查询、路径、应用名、剪贴板内容、异常详情或凭据。Windows `--ui-snapshot` 是固定的离线合成验收入口，不创建监听器，不触及用户存储或系统剪贴板。

- 无权限个人模块只能返回复制文本（含双端隐藏复制 `.copyConcealed` / `ResultAction.CopyConcealed`）、空动作、回填查询或打开 YTools 设置。文件动作必须声明并获得 `LocalFileRead`，且路径必须是本机绝对路径。个人模块不授予网络能力；构建检查会拒绝直接网络、动态代码和 Shell API。
- 双端共享的离线纯逻辑（`ExpressionCalculator`、`TranslationCore`、`NumberTools`、`TextTransform`、`Generators`、`SensitiveTextDetector`）以及 `YTCE2` 加密同步信封由 `Tests/SharedVectors/` 下的跨语言 JSON 测试向量同时在 XCTest 与 xUnit 中验证，防止双端行为或线格式漂移。Windows `SettingsWindow` 按职责拆分为多个 `partial` 文件（`SettingsWindow.xaml.cs`、`SettingsWindow.SearchAndApps.cs`、`SettingsWindow.ToolsAndTranslation.cs`、`SettingsWindow.Controls.cs`）。


## 明确不包含

- 插件市场、在线安装和远程插件
- WebView/JavaScript 插件运行时
- 动态加载未签名的程序集、库或脚本
- 心跳、遥测、广告、自动更新和启动联网
- 通用 HTTP Server、MCP Server 或任意 Shell API

## 自用工具的扩展方式

所有工具实现 `IYToolsModule` 并注册到 `SearchCoordinator`。内置系统模块由宿主显式授予所需能力；个人模块默认无权限。所有模块都需要重新编译，不存在运行时安装。完整示例见 `MODULE_DEVELOPMENT.md`。

无权限个人模块只能返回复制文本、空动作或打开 YTools 设置。文件动作必须声明并获得 `LocalFileRead`，且路径必须是本机绝对路径。个人模块不授予网络能力；构建检查会拒绝直接网络、动态代码和 Shell API。

## 权限策略

- AI 翻译凭据按经过校验的完整请求地址加密保存。旧版未绑定凭据需要在设置中重新输入。缓存区分凭据版本，Windows 请求截止时间覆盖响应头和正文。
- 自动粘贴使用复制时取得的剪贴板版本及操作开始时捕获的应用或窗口。所有等待结束后才做最后一次核对。macOS 将粘贴事件定向发送到目标应用的 PID。

- 计算器/单位换算/文本统计：无权限。
- 词典：只读内嵌 CC-CEDICT，索引在启动阶段后台预热；自动词典查询不会阻塞首字符结果，显式 `dict/词典` 查询仍保证完整结果。
- 应用启动：Windows 自动索引开始菜单、WindowsApps 与 AppsFolder，并允许用户显式加入本机 `.exe`、`.lnk`、`.appref-ms`；macOS 自动索引 `/Applications`、`/System/Applications`、`/System/Cryptexes/App/System/Applications`、`~/Applications`，并允许显式加入其他位置的有效 `.app` bundle。自定义项拒绝相对路径、URL、其他扩展名和启动参数；macOS 还会解析符号链接并验证 bundle identifier。Windows AppsFolder 使用受类型约束的 `ActivateApplication(AppUserModelId)`，macOS 使用类型化 `.open(URL)`，不机械共享平台激活动作。
- 文件搜索：Everything 使用官方 QUERY2 `WM_COPYDATA` 只读本机 IPC，无需 SDK DLL；它不联网、不读取 Everything 数据库。请求发送与回复等待均有 800ms 上限，支持取消，返回数量、偏移、长度和绝对路径均经校验。若两端完整性级别不同则显示诊断并使用回退扫描器。回退扫描器在后台运行，跳过 AppData、node_modules、系统目录并限制访问条目数。
- 剪贴板：单一管理器读取系统剪贴板；默认排除密码管理器进程与敏感格式（含 Windows 的 `ExcludeClipboardContentFromMonitorProcessing`），支持自定义忽略进程、暂停、固定和分段清理。在历史面板中再次复制某条内容会把该条更新为最新（排序与保留期随之刷新，并作为加密 Upsert 同步到其他设备）。持久化使用 AES-GCM，本机密钥由 Windows DPAPI 或 macOS 登录钥匙串保护；文本/文件默认记录，图片默认关闭且单项限制 5 MB。两端使用相同的可选坚果云同步协议：固定 HTTPS WebDAV 端点和应用密码；同步口令经 PBKDF2 派生 AES-GCM 密钥。每条新增内容是独立密文文件，重复复制仅增加本机计数。客户端每 15 分钟只读取每设备的 4 KiB 变更标记，标记序号未前进时不下载加密记录；历史面板可手动强制同步。收到的远端事件先写入加密的 durable inbox，只有历史记录成功落盘后才确认消费；删除以 tombstone 合并，密钥缺失或保险库损坏时保持只读而不确认事件。加密保险库操作在专用工作线程上按派发顺序串行执行，清单写入采用临时文件原子替换。
- 窗口位置：拖动后的左上角换算为显示器工作区中的比例并保存；显示器变化时自动钳制在可见区域。
- 托盘：可按偏好隐藏，隐藏后全局快捷键、剪贴板监听与后台运行不受影响。
- 启动器样式：极简（默认）、经典、现代、玻璃四种原生预设，通过布局令牌与半透明画刷实现，不加载外部主题资源。面板坐标统一换算为 WPF DIP，在高 DPI 和多显示器工作区内钳制；文件预览展开时保留主结果区宽度。
- 应用图标：结果首帧使用通用字形，Shell/AppsFolder 图标在后台提取并冻结后写入进程缓存；缓存完成只刷新结果图标，不阻塞输入和排序。
- 系统命令：只允许编译期固定的动作；关键词可在设置中修改或关闭，但永远不会成为 Shell、URL 或可执行参数。清空回收站始终二次确认；不读取受保护目录内容。
- 网络：主程序默认没有任何网络模块。用户明确开启坚果云剪贴板同步后，唯一允许的外联是固定 `https://dav.jianguoyun.com/dav/` HTTPS WebDAV 端点；同步内容在离开设备前端到端加密。统一安全扫描只对 macOS `ClipboardCloudSyncService` 的受限 `URLSession` 调用和 Windows 同名服务的 `WebDAVClient` 放行，并验证固定端点。macOS 的 AI 翻译是第二个用户明确启用的外联：`AITranslationModule` 只在查询以翻译关键词开头时、在输入停顿后调用 `AITranslationService`；翻译窗口 `TranslatorWindowController` 同样经该服务发送请求。端点校验、方向判断与请求/响应格式是 `YToolsCore/TranslationCore.swift` 中的纯逻辑并有单元测试；扫描只对该服务文件放行受限 `URLSession`，并限制 URL 字面量为审计过的预设。新增 `ResultAction.openTranslator` 只能打开翻译窗口并填入不超过 5,000 字符的文本。Windows 端同构移植：`Core/TranslationCore.cs`（方向、关键词、`TranslationEndpointPolicy.TryCreateRequestUri`、请求/响应 JSON）有 xUnit 与 `--selftest` 覆盖；`Services/Modules/AITranslationModule.cs` 由 `LauncherModel` 按查询注册，`RegisteredSearchModule.Timeout` 为它单独放宽到 35 秒（其他模块仍为 2 秒，结果逐批发布，不会被它拖住）；`UI/TranslatorWindow` 是置顶小窗；`Services/AITranslationService.cs` 是唯一放行 `HttpClient` 的文件。`ResultAction.OpenTranslator` 经 `ActionDispatcher` 回调打开小窗，同样受 5,000 字符上限约束。
- 剪贴板粘贴：Windows `PasteService` 在显示启动器/剪贴板/翻译窗前记住非 YTools 的前台 HWND；剪贴板历史选中（Enter、单击、Ctrl+1–9）后先复制、隐藏面板，再 `SetForegroundWindow`（必要时 `AttachThreadInput`）切回、轮询确认前台后以 `SendInput` 发送固定的 Ctrl+V。`PanelCommandRouter` 新增 `CopyClipboardItemOnly`（Ctrl+Enter），数字快选在剪贴板模式同样生效。

## 沙箱取舍

Windows 桌面应用以普通用户权限运行，数据目录位于 `%APPDATA%\YTools` 并做 ACL 收紧；未使用代码签名或 MSIX 沙箱。Windows 的剪贴板、Snippets、最近文档和同步保险库共用一个由 DPAPI CurrentUser 保护的随机主密钥，并以用途不同的加密文件分隔数据。若未来需要对外分发，建议补充代码签名并评估 MSIX 打包。
