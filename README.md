# 航线尺 JumpLine

Windows 桌面地图工具。支持九张地图的航线跟随、跳点计算和直线与沿路线测距。七张地图另有密室参考标记。

**[下载航线尺 1.2](https://github.com/StaryLow349671/PUBG-JumpLine/releases/download/v1.2/JumpLine-1.2.exe)** · [发布说明和校验值](https://github.com/StaryLow349671/PUBG-JumpLine/releases/tag/v1.2) · [使用说明](src/使用说明.txt) · [项目交接](HANDOFF.md) · [交接 PDF](https://github.com/StaryLow349671/PUBG-JumpLine/releases/download/v1.2/JumpLine-1.2-handoff.pdf)

## 自定义快捷键

点击主窗口的“键位设置”，选择操作右侧的按键，再按下新键。支持为全部 11 项操作分别设键，可搭配 Ctrl、Alt、Shift。按 Esc 取消录入。重复键位会在草稿中互换，确认后点“保存并使用”。

在“更多”切换 F 键、Ctrl + F 键或自定义方案。预设会保留已保存的自定义键位。程序在当前用户的本地应用数据目录保存方案和键位。下面的示例使用默认 F 键。

## 快速上手

在 Windows 10 / 11 上使用，依赖 .NET Framework 4.8。退出旧版后双击程序，选择“开启悬浮”。建议先用全屏地图截图试算，或在“更多”中打开试算地图。点击任务栏图标可暂停并释放快捷键。

1. 打开全图，鼠标移到地图所在屏幕，按 **F6** 识别地图、比例尺和航向。
2. 指向起点和终点，各按一次 **F3**。继续按 F3 添加途经点。按 **Shift+F3** 撤销最后一点，按 **F2** 清空测距。
3. 如需计算跳点，确认蓝色箭头的方向后，指向落点按 **F7**。卡拉金用 600 米，其他地图用 800 米。沿航向第一次达到这个距离时显示绿色跳点，航线全程在圆外时显示橙色最近点。
4. 按 **F5** 开关密室标记，按 **F9** 返回航线。失去定位后标记会暂时隐藏，恢复定位后重新绘制。

**直线**只计算首尾两点的平面距离。**沿路线**按取点顺序累加各段。例如先向东 300 米再向北 400 米，直线为 500 米，沿路线为 700 米。程序不会自动规划道路或计算坡度。

| 快捷键 | 其他操作 |
| --- | --- |
| F8 | 确认航向，或按飞行方向依次取两点修正航线 |
| Shift+F8 | 反转航向 |
| F9 / Shift+F9 | 显隐航线与测距 / 移动提示框 |
| F10 | 清空航线和落点，保留测距与比例尺 |

## 运行范围

- 地图定位使用屏幕图像、网格和地形特征。识别时读取一帧，跟随时持续采样。主程序在本地处理，不保存截图，不联网，不访问游戏内存，不模拟操作。
- 萨诺、卡拉金支持航线和测距，地形特征取自全图截图。艾伦格、米拉玛、泰戈、荣都、维寒迪、帝斯顿和帕拉莫还支持密室标记。87 个点位仅供参考，不能判断当局是否开放。这七张地图的地形和点位资料来自 [PUBGIntel](https://www.pubgintel.com/pubg-maps) 和 [PUBG Info Lab](https://knews.today/apps/pubg/zh-cn/secret.php?map=deston)。
- 工具仅按地图平面距离计算，不跟踪飞机当前位置。请在全图定位后手动取点。显示设置、画面遮挡和游戏更新可能影响识别。
- 本项目与 KRAFTON 无隶属关系，未经官方授权。已做本地桌面、截图和录像回放测试，未完成实际对局验收。请先查阅 [PUBG 行为规则](https://pubg.com/zh-cn/clause/rules_of_conduct/label_steam/latest)，自行判断使用风险。

## 编译与测试

在仓库根目录打开 Windows PowerShell 或 PowerShell 7，执行以下命令。

```powershell
.\src\build.ps1
.\src\JumpLine.exe
```

关闭程序后运行基础检查。测试程序会在本地生成界面预览。

```powershell
.\tests\verify.ps1
```

可加 `-Desktop` 测试真实桌面热键和悬浮窗口，或加 `-Replay` 用仓库内的数值定位记录进行回放。`-Maps` 和原录像解码测试依赖未公开的测试素材。详见[开发说明](src/README.md)。

## 版本

- [v1.2](https://github.com/StaryLow349671/PUBG-JumpLine/releases/tag/v1.2) 新增自定义快捷键，包含 1.1.1 的萨诺跟随与卡拉金 600 米跳点修复。
- [v1.1](https://github.com/StaryLow349671/PUBG-JumpLine/releases/tag/v1.1) 增加两点直线与多点沿路线测距，支持撤销、独立清空和跨缩放取点。
- [v1.0](https://github.com/StaryLow349671/PUBG-JumpLine/releases/tag/v1.0) 提供自动识别、800 米跳点、密室标记与缩放跟随。
