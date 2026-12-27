# 截屏工具 · 实施记录

本机实测于 2026-12-27。试用版遵循 [PRD](../PRD.md)，保留 [计划](../Development-Plan.md) 中尚未验证的项目。

## 构建和分发

- 系统原有 dotnet 仅提供运行时。项目内使用微软 .NET 10.0.405 SDK，安装前比对官方发布元数据的 SHA-512。位置为 .tools/dotnet，没有永久更改 PATH 或系统运行时。
- WPF 应用使用 PerMonitorV2 清单，Windows Forms 负责托盘与系统颜色选择。Windows 目标为 net10.0-windows10.0.19041.0。以 win-x64 自包含单文件交付，首次启动会释放本机依赖，含 SkiaSharp。发行目录附带依赖许可和使用说明。
- 运行 ./build.ps1 -Publish 先编译并跑 xUnit，再输出到 artifacts/portable。发布时取 EXE、README 和 Licenses，无需复制调试符号。
- 试过压缩单文件约 81 MB 及未压缩约 194 MB。为减少常驻程序的解压内存，选用未压缩程序。该机分别在程序启动后观测到约 131 MB 与 81 MB 私有内存，测量时间和缓存状态有差异。最终版完成一次截屏及重截 3 秒后工作集约 153 MB，私有内存约 233 MB，仍有优化空间。

## 屏幕和界面

- 试用版 3 在创建 WPF 对象前读取低资源偏好，默认使用软件渲染。设置变更需完全退出后重新启动。设置中可恢复系统默认渲染路径。使用 `dotnet run -c Release --project tools/DesktopProbe -- --stress` 跑 120 轮，另起进程设置 `PROBE_HARDWARE=1` 对照。测试将单轮操作隔离在独立方法中，防止最后一轮的局部变量干扰弱引用统计。
- 背景最长边缩到 640 像素，用镜像边缘在缩略图上计算一次模糊，切换时动画仅改变透明度。面积不超过虚拟桌面一半的选区复制为独立位图，避免小图持有整张桌面。大选区保留裁切视图，减少额外复制。

- Windows 层调用 DwmFlush 后捕获虚拟桌面到自顶向下的 Bgr32 DIB。显示遮罩前获取单帧，放大镜、显示和最终裁切共用它。桌面坐标使用物理像素，矩形右下界不包含在内。原生 GDI 取帧在 4096 × 2160 的几次独立测量中用时约 55–73 ms。普通界面色块采样见试用版 4，尚未对比其他捕获后端和 HDR 高光。
- 编辑器定位到与选区交集最大的显示器。截图按图像坐标绘制，Canvas 的 ScaleTransform 仅用于视图。冻结帧下采样后执行高斯模糊，通过局部亮度、胶囊边缘采样、透明渐变和跟随鼠标的高光实现玻璃效果。动效可关闭。
- 热键冲突时保留现有应用注册。默认 Alt+A 失败则尝试 Ctrl+Alt+A、Ctrl+Shift+F8。成功的替代键在托盘中显示并随偏好写入，用户可自行改回。R 仅在当前编辑窗口且非文本输入时处理，兼容中文输入法发出的 VK_PROCESSKEY。
- DesktopProbe 是显式本机诊断工具，以 --in-memory 启用。它尝试注册快捷键、取一帧桌面并循环创建不可见编辑窗口，不写剪贴板或桌面截图。运行真实程序时注册测试会因键位已占用而失败。

## 图像、数据和 OCR

- 记录原图、矢量标记和坐标变换。撤销栈保存场景引用，试用版 2 按一次滑块拖动合并修改，取代原先的 600 ms 计时。导出重画编辑内容，忽略选择柄、视图效果和 OCR 层。PNG/JPG 用 WPF，WebP 用 SkiaSharp 3.119.4。采用创建新文件并在重名时追加序号的策略。
- 胶囊圆端按实际高度的一半计算，描边中心和内层高光分别向内缩半个和一个描边宽度。箭头使用一个闭合轮廓绘制杆、三角尖和圆尾，面板预览和导出调用同一绘制方法。
- 剪贴板提供 PNG、Bitmap 和原生 CF_DIB。可用 `dotnet run -c Release --project tools/DesktopProbe -- --synthetic` 检查重复操作，不读取屏幕、不注册全局快捷键、不写系统剪贴板。
- 本机使用 Windows.Media.Ocr。安装的 zh-Hans-CN 与 en-US 可读出混排样张，双引擎合并英文片段及标点。小图放大识别，识别框映射回原始像素。单独中文引擎在 750 × 120 合成样张上的一次初测为首次约 19 ms、重复约 9 ms，不代表完整界面耗时。没有安装或实测 PaddleOCR，未做两者性能优劣结论。
- 本地设置文件为 %LOCALAPPDATA%\ScreenshotTool\settings.json，只持久化设置与保存路径。开机启动入口显式切换当前用户 Run 项。本次没有改变开机启动状态。

## 试用版 4 兼容性验证

- 框选时 DPI 改变会刷新显示器缓存和指针位置，显示器布局改变则取消旧选区。编辑时等待 WPF 更新布局后重新定位并适配视图，保留原图和标记，缩放和平移重置。
- OCR 只处理独立灰度缓冲区，保留白色边距。按中位亮度判断深色背景，使用灰度直方图拉伸中等对比度范围。英文对齐同时搜索相邻行区间，减少词框跨边界时的漏匹配。
- 运行 `dotnet run -c Release --project tools/DesktopProbe -- --color-check` 会短暂显示标准色块，在内存中抓帧并输出采样值。该检查只能评估普通界面颜色。
- 运行 `dotnet run -c Release --project tools/DesktopProbe -- --clipboard-check` 在独立窗口站写入合成图，启动 Windows PowerShell 通过 WinForms 验证粘贴。无法创建隔离环境时直接失败，不向交互剪贴板写入数据。

## RC1 构建与回归

- PowerShell 7 运行 `./packaging/package.ps1`。固定 Inno Setup 6.7.3 和简体中文语言包的来源及 SHA-256，只在 .tools 中解包。调用 build.ps1 完成测试与自包含发布，安装包与 ZIP 共用同一份 EXE、README 和许可。产物位于 artifacts/release 下的版本目录。版本来自 EXE 元数据，后续升级须递增 FileVersion。
- 使用固定的 WinSnipMark 安装标识和当前用户的 Programs 目录。沿用应用已有互斥量，要求用户自行保存并退出。升级前检查版本及文件占用。设置、历史和截图不列入安装文件，卸载时按完整命令匹配登录启动项。
- 打包后运行 `./packaging/test-install.ps1 -Previous 'D:\ChatGPTFiles\ScreenshotTool\Preview'`。参数指向较旧的解压便携包。测试使用随机安装标识、同名独立测试快捷方式和临时 HKCU 子键，禁用压缩以节省构建时间。结果和安装日志保留在 artifacts 的独立目录。测试不会启动托盘应用，也不修改用户的实际登录启动项。

## RC2 更新检查

- 右键托盘手动查询。默认不定时联网，用户开启后每分钟在空闲时判断是否距上次完成检查已满 24 小时。保存 UTC 时间避免重复启动时反复请求。失败时仍可手动重试。
- 请求固定的 GitHub Releases API，只读取第一页最多 100 条公开记录。禁用 Cookie 和自动重定向，超时 8 秒，响应上限 4 MiB。按项目标签的三段数字、preview / rc / 正式版顺序和构建序号比较。仅接受可选 v 前缀和项目约定的版本格式。打开网页时从固定仓库地址与已验证标签构造链接。
- 执行 `dotnet run -c Release --project tools/DesktopProbe -- --update-check` 可单独检查公开接口。自动化测试使用内存模拟响应，不依赖网络和 GitHub 配额。
- 在 Windows PowerShell 5.1 或 PowerShell 7 中运行 `./packaging/verify-release.ps1 -Directory 'D:\ChatGPTFiles\ScreenshotTool\RC2'`，验证同一目录下安装包和 ZIP 的哈希、版本以及 ZIP 内的许可与说明。无需启动安装器。清单用于核对文件完整性，不能替代数字签名。
