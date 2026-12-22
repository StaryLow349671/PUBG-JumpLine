# 航线尺 1.2

独立 Windows WPF 程序。地点表和地形识别特征已嵌入 EXE，使用方法及数据来源见《使用说明.txt》。

萨诺和卡拉金现可跟随地图缩放与拖动。卡拉金跳点半径为 600 m，其余地图为 800 m。两图支持航线与测距，未收录密室。主程序沿用 1.1 的单实例锁，切换前请退出旧版。

1.2 可通过主窗口“键位设置”编辑全部 11 项操作。“更多”可在 F 键、Ctrl + F 键、自定义之间切换。配置文件为 `%LOCALAPPDATA%\JumpLine\keys.cfg`，仅存方案和键位。

## 构建

安装 Windows 10 / 11 与 .NET Framework 4.8 后，在解压目录打开 PowerShell。

```powershell
.\build.ps1
.\JumpLine.exe
```

交付版重命名为“航线尺1.2.exe”。测试前请先退出主程序，确保所选方案中的快捷键可用。

默认 F5 切换密室，F6 自动识别地图与航线，F7 在鼠标位置选落点。F3 取测距点，Shift+F3 撤销，F2 清空测距。其余快捷键和试算地图收在“更多”中。Overlay.cs 的 Hotkey 定义逻辑操作编号，Bindings.cs 负责按键映射、组合键名称、存储和校验，KeyEditor.cs 管理改键与方案切换。Chart.cs 与系统热键注册读取同一套键位。

```powershell
.\build.ps1 -Checks
.\Checks.exe
.\Checks.exe --desktop
```

普通测试检查几何和取点流程并生成界面预览。桌面测试短暂注册热键、创建透明窗口和点位图标，模拟输入结果，验证快捷键、按钮、穿透、显隐和自动停止。只有测试版会写入 PNG。

另有 `Checks.exe --map <首张全图>` 和 `Checks.exe --sequence <全图1> <全图2> <放大1> <放大2> <放大3> <局部图>`，使用本次验收的特定截图，未在源码包内分发。

验收用的 `Checks.exe --follow <第二张全图> <放大1> <放大2> <放大3> <蓝线错位图>` 会验证航向、屏外投影、往返缩放和与红白航线的偏差，生成 follow-0.png 和 follow-1.png。随后回放 120 次内存帧，测量识别和更新调度，不包含桌面抓屏和屏幕绘制。

`Checks.exe --small <截图目录>` 复测萨诺全图和放大图、卡拉金全图和另一局四张放大图。文件名为 sanhok-full.png、sanhok-zoom.png、karakin-full.png、karakin-1.png 至 karakin-4.png。原始截图仅本地留存。

## 文件

- App.cs、Main.xaml 和 Overlay.cs 管理主窗口、快捷键和悬浮层。Chart.cs 绘制练习地图与跳点。Flight.cs 在首次定位或改点时记录地图归一化坐标，每帧投影航线与落点并重新计算圆、跳点和最近距离。
- Capture.cs 处理单帧读取。MapScan.cs、GridReader.cs 从局部亮暗差拟合网格周期和相位。RouteReader.cs 用红色像素估计航线，验证红白交替图案，并匹配三角形和圆形。
- MapWatch.cs 负责两种模式的高频地图采样、缓冲复用、失焦检测和失配隐藏。RoomMode.cs 独立显示可穿透的密室图标。Landmarks.cs 在一系列网格候选位置比较局部地形梯度，判断地图、缩放和视图原点。
- Terrain.bin 保存地形方向特征。Rooms.csv 的 x、y 为从左上角计算的归一化坐标，grid 为每边的黑格数。地图分组和顺序必须与 Terrain.bin 保持一致。
- MakeTerrain.cs 生成地形特征，Stress.cs 为七张地图各模拟 15 帧，从全图放大至 16 倍，再缩回全图。这两个开发工具不参与主程序构建。工具的原始数据格式及调用方式见 tools.ps1。

最大缩放时，程序会尝试从低对比度白格或稀疏网格估算比例尺，再用地形确认。地图页签和工具栏只能延长等待时间，不能用于推算点位。失配时暂停绘制，保留归一化坐标。恢复时即使视图和失配前相同也强制重绘。F6 通过 Flight.Rescan 在同一地图上比对航线，避免裁切或误按造成记录丢失。

SmallMaps.bin 独立保存萨诺和卡拉金的地形方向特征。需要重新生成时在源码目录运行 `.\tools.ps1 -Task MakeSmallMaps -InputDirectory <截图目录>`。这一步只用两张居中全图，排除上下界面区域。常规构建直接嵌入已有特征，无需原始截图。

原七张地图的地形特征和多数点位来自 [PUBGIntel](https://www.pubgintel.com/pubg-maps)，帝斯顿安全室补充资料和第二套测试底图来自 [PUBG Info Lab](https://knews.today/apps/pubg/zh-cn/secret.php?map=deston)。实际地图更新可能导致点位变化。
