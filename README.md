# RevitWatch v2 · Revit 实时监测与抢救工具

> 方案 C：内部只读心跳插件 + 外部看门狗。目标只有一个——**准确判断 Revit 是否卡死**，并在确认恢复后保住未保存的模型改动。
>
> 红线：全程只读监测 · 不结束 Revit 进程 · 不隔离或禁用任何插件 · 不写模型。唯一处置动作是：确认卡死并恢复后，**先备份，再发送 Ctrl+S**。

支持版本：Revit 2018 / 2019 / 2020（64 位 Windows）。零外部依赖，无需安装 .NET 运行时或管理性服务。

---

## 一、它由什么组成

| 组件 | 位置 | 作用 |
|---|---|---|
| `RevitPulse.dll`（×3 版） | `RevitPulse\2018\` `2019\` `2020\` | 在 Revit 进程内以 UI 线程 200ms 定时器写共享内存心跳 `Local\RevitPulse_<PID>`；发布版本、心跳时间、序号、活动模型路径、`IsModified`、保存起止时间。无界面、无模型写入、全异常兜底 |
| `RevitWatch.exe` | 工具根目录 | 外部看门狗：单窗口仪表盘 + 系统托盘。每 2 秒采样并判定，拥有全部判定、抢救、日志与告警逻辑 |
| `RevitWatch.exe` 内置证据 | — | Win32 消息泵 RTT、UI 主线程 CPU 增量、弹窗标题、journal 尾部、系统事件（Display 4101 / Application 1002）、WCT 等待链（仅确认卡死后） |
| `install.cmd` / `uninstall.cmd` | 工具根目录 | 部署 / 卸载三版心跳插件到 `C:\ProgramData\Autodesk\Revit\Addins\{2018,2019,2020}\` |
| `检测Revit卡死.cmd` | 工具根目录 | 双击入口：启动 `RevitWatch.exe` |
| `legacy\` | `legacy\` | 旧版 PowerShell 降级方案（`check_revit_hang.ps1`、`.vbs`、v7 教程），仅在不想装插件时备用 |

**数据流**：`Revit 进程 → RevitPulse.dll → 共享内存 MMF → RevitWatch.exe 融合外部证据 → 状态机 → 界面/托盘/日志/抢救`。

---

## 二、判定逻辑：泵优先 + 迟滞

判定不是单一阈值，而是两条正交证据的组合，外加持续性与恢复确认：

- **主判据是消息泵**：`SendMessageTimeout(WM_NULL)` 是否超时、RTT 是否超过会话健康期基线的 3 倍（基线自适应，最低 200ms、上限 1000ms）。
- **辅助判据是内部心跳与 UI 主线程 CPU 增量**，用于区分"忙"和"死"。
- **迟滞**：连续 4 个 tick（约 8 秒）异常才升级为确认级；连续 2 个 tick 正常才降级。

| 界面显示 | 内部状态 | 含义与建议 |
|---|---|---|
| 健康 | `HEALTHY` | 界面线程存活且响应正常 |
| 响应变慢 | `DEGRADED` | 泵仍通过但 RTT 超过基线，建议先手动保存 |
| 启动宽限 | `STARTING` | Revit 启动后 120 秒内不判定 |
| 正在保存/同步 | `SAVING` | 心跳报告正在保存或同步，此时不打断、不发保存键 |
| 忙计算 | `BUSY_COMPUTING` | 泵超时但 UI 线程 CPU 在推进：长操作，不是死锁，可等待或布防抢救 |
| 疑似卡死 | `SUSPECT_HANG` | 泵超时 + 心跳停止 + UI 线程 CPU 停滞，尚未达确认次数 |
| 确认卡死 | `CONFIRMED_HANG` | 上述证据持续成立，写日志、弹气泡、抓 WCT 等待链 |
| 疑似卡死(降级) | `SUSPECT_HANG_FALLBACK` | 未装插件或插件未运行，纯外部判据达到阈值 |
| 观察中 | `OBSERVING` | 降级模式下首次异常，等待复核 |

---

## 三、抢救模式（四道闸门）

1. **开启前校验**：必须能从心跳读到活动的 `.rvt` 模型文件；读不到直接拒绝并提示。
2. **后台备份**：模型原文件 + 最新 journal（共享读方式流式复制）+ 最近 2 个 Autosave 副本；备份到 `<工具目录>\revit_rescue_backup\<时间戳>\`。备份失败则不布防。
3. **必须先观测到卡死**：布防后只有真实出现过 `疑似卡死 / 确认卡死` 才允许进入保存流程；否则状态行一直显示"尚未观测到卡死，不会发送保存键"。
4. **恢复二次确认 + 发送校验**：恢复后需连续 2 个 tick 稳定健康；发送前紧邻检查前台窗口确属 Revit，否则不发键；发送后校验模型文件时间戳变化或 journal 新增保存记录，未核实则提示人工检查。

附加规则：保存中（`SAVING`）自动等待不打断；盯守超过 30 分钟自动停止并提示归档重启；Revit 退出或重启时写 `REVIT_RESTARTED` 并自动停止抢救。

---

## 四、安装 / 卸载 / 启动

### 安装插件（首次或换机时）

1. 关闭 Revit。
2. 右键以管理员身份运行 `install.cmd`，应看到 `INSTALL_RESULT: OK`。它把三版 DLL 与 `.addin` 写入 `C:\ProgramData\Autodesk\Revit\Addins\{2018,2019,2020}\`。如需静默执行（跳过结尾暂停），可传 `-q` 参数；`uninstall.cmd` 同理。
3. 启动对应版本 Revit，插件随启动加载（无界面、无按钮）。首次加载未签名附加模块时，Revit 会弹出「无法验证该附加模块的发布者」安全警告：按需选择「加载一次」（仅本次）或「总是载入」（后续不再提示）；选择「不加载」则心跳不建立，看门狗进入降级模式。

### 启动看门狗

双击 `检测Revit卡死.cmd` 或 `RevitWatch.exe`：出现唯一仪表盘窗口 + 托盘图标（绿色=健康，橙色=忙/保存/变慢，红色=确认卡死）。重复双击只激活已有窗口；点窗口 `X` 隐藏到托盘，托盘右键可"显示窗口 / 退出监测"。

### 卸载 / 回滚

- 右键以管理员身份运行 `uninstall.cmd`（只删除 `RevitPulse.addin` 与 `RevitPulse\` 子目录），重启 Revit 即完全卸载，插件不加载、无残留。
- 看门狗是独立 exe，关闭即停；旧版 `legacy\` 脚本随时可用。

---

## 五、日志与状态文件

| 路径 | 内容 |
|---|---|
| `%TEMP%\revit_watch_events.jsonl` | 状态迁移日志（UTF-8）：`{ts,state,evidence}`；确认卡死时额外写入前 60 个 tick 的趋势上下文（`state=RING`）。超过 2MB 自动截断保留最近 400 行 |
| `%TEMP%\revit_watch_state.json` | 抢救布防状态与最近备份目录 |
| `selftest.log`（工具根目录） | `-SelfTest` 自检结果（`RESULT=PASS/FAIL`） |

事件 `evidence` 字段键名（`heartbeat=`、`pump=`、`model=`、`modified=` 等）保持英文，便于脚本解析与历史对照。

---

## 六、重新构建（可选）

只需系统自带的 .NET Framework 4.x 编译器 `csc.exe`（`%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`）。

1. `RevitPulse\build.cmd`：用三版 `RevitAPI.dll` / `RevitAPIUI.dll` 编译三份 `RevitPulse.dll`。脚本中 3 处 `/r:` 引用默认指向 `%WORKDRIVE%\WORK\REVIT\<年>\Revit <年>\`（示例 `D:\WORK\REVIT\...`），请按本机 Revit 安装路径修改这 3 行。
2. `RevitPulse\build_watch.cmd`：编译 `RevitWatch.exe` 到工具根目录。`RevitWatch.cs` 含中文，已存为 UTF-8 with BOM，脚本带 `/codepage:65001`。
3. `RevitPulse\build_all.cmd`：一键完成以上两步并运行 `RevitWatch.exe -SelfTest`，应看到 `RESULT=PASS` 与 `ALL_BUILD_OK`。

**编译前请先关闭正在运行的 `RevitWatch.exe`**，否则输出文件被占用会报 `CS0016`。

---

## 七、已知限制

- 本地 `RevitWatch.exe` 已于 2026-12-26 重编，`-SelfTest` 为 `RESULT=PASS`（自检合成样本补上 `BeatAgeSec` 字段，迟滞序列按 `ENTER_BAD` 动态生成）；三版 `RevitPulse.dll` 仍为 2026-12-23 构建。
- 2018 / 2019 / 2020 三版均已完成真机加载验证（journal 出现 `API_SUCCESS`，心跳 MMF `Local\RevitPulse_<PID>` 200ms 推进）；首次加载未签名附加模块时需选择加载，且需重启 Revit 后生效。
- 已基于 2026-12-23 至 12-26 其他电脑运行日志（28 次 `CONFIRMED_HANG`，系统事件 Display 4101 / Application 1002 均为 0）将迟滞调为 4 tick（约 8 秒）、基线上限设为 1000ms；仍无 Windows 1002 挂起事件样本，阈值需继续结合日志标定。
- 监测为只读外部观测 + 内部心跳，不会也不应修改模型内容。

---

## 八、目录结构

```text
.
├── README.md
├── LICENSE
├── .gitignore
├── RevitWatch.exe                 # 外部看门狗（单窗口仪表盘 + 托盘）
├── install.cmd / uninstall.cmd    # 部署 / 卸载三版心跳插件
├── 检测Revit卡死.cmd               # 双击启动看门狗
├── addin\                         # install.cmd 实际使用的 .addin（指向 ProgramData）
│   ├── RevitPulse_2018.addin
│   ├── RevitPulse_2019.addin
│   └── RevitPulse_2020.addin
├── RevitPulse\
│   ├── 2018\2019\2020\RevitPulse.dll
│   ├── addins_template\           # 自定义部署用 .addin 模板（Assembly 为占位符，需自行改为实际绝对路径）
│   ├── build.cmd / build_watch.cmd / build_all.cmd
│   └── src\                       # RevitPulse.cs / RevitWatch.cs / Evidence.cs
└── legacy\                        # v7 旧版 PowerShell 降级方案（不装插件时备用）
```

## 九、输入输出示例

**输入**：Revit 2018/2019/2020 进程 + 打开的 `.rvt` 模型；首次运行需 `install.cmd` 部署插件并重启 Revit。

**输出（界面状态行）**：

```text
HEALTHY  PID=39316  heartbeat=alive seq=320 yr=2020 beatAge=0.1s pump=pass(0ms, base=2852ms) hungFlag=no modal=no model=(none)
```

**输出（事件日志 `%TEMP%\revit_watch_events.jsonl`）**：

```json
{"ts":"2026-12-26 15:16:33","state":"HEALTHY","evidence":"PID=39316  heartbeat=alive seq=320 yr=2020 beatAge=0.1s pump=pass(0ms, base=2852ms) hungFlag=no modal=no model=(none)"}
```

**输出（抢救备份，仅手动点击布防且四道闸门全通过后）**：`<工具目录>\revit_rescue_backup\<时间戳>\` 下的 `.rvt` 原文件、最新 journal、最近 2 个 Autosave；恢复并校验成功后写 `SAVE_VERIFIED`。
