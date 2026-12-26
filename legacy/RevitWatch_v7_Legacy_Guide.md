# Revit Live Monitor + Rescue Tool - User Guide

> v7 - Windows 10/11 64-bit - zero dependencies - no bridge - read-only monitoring throughout; the only action is "auto-save after recovery". Never terminates the process.

---

## 1. One live dashboard on launch (single window)

Double-click the desktop shortcut "**Revit Hang Detector**" (or `<tool dir>\<launcher>.cmd`) - **only one window opens**: the Revit live monitor dashboard. No black console (the script hides it on startup), no text report, no other windows. Double-clicking again does not open a second window; it brings the existing window to the front.

Top to bottom:

- **Status lamp + large verdict**: Green = Healthy - Yellow = Dialog Blocked (Clickable) - Orange = Busy Computing / Possible Loop - Red = Suspected Deadlock - Gray = Startup Grace / Not Running. Refreshes every 2s.
- **Hardware Usage (Live)**: machine CPU % - process memory / private memory MB - GDI - User handles - system free RAM - GPU utilization / VRAM / temperature (when nvidia-smi is available) - journal idle minutes - uptime.
- **Responsiveness Evidence (Live)**: main window message pump Pass/Timeout - OS hang flag - frozen windows n/m - modal dialog (clickable/frozen) - [Repeated hang] marker.
- **Cause Inference (Refresh every 30s)**: suspects ranked by evidence strength (add-in/injection, GPU x hardware acceleration, memory, GDI, missing links, journal time gaps).
- **Rescue Mode button** + status line.

Close this window to exit. Without arming rescue, the tool only monitors passively.

---

## 2. Rescue Mode (core feature)

Click "Arm Rescue Mode (Save on Recovery)":

1. **Back up first**: copies the on-disk model file + journal into `<tool dir>\revit_rescue_backup\<timestamp>\` (so it can be restored).
2. **Watch**: checks responsiveness every 2s, **never terminates the process**.
3. **Auto-save on recovery**: once Revit responds again with no modal dialog blocking it, activates the window and sends **Ctrl+S** to save to disk.
4. **Return to monitoring automatically**: after saving, rescue mode **turns itself off** and the window returns to normal live monitoring; the status line shows "saved -> returned to monitoring".
5. **Safety gates**: if a modal dialog is still blocking on recovery, or the model file backup failed, no keystrokes are sent blindly; the window only prompts for manual action/save, and rescue stays armed until one successful save.

Click the button manually at any time to stop rescue.

> Rationale: unsaved changes live only in Revit memory and cannot be extracted by an external program; many "hangs" are long operations that recover on their own. Rescue watches for that recovery moment and presses Save for you.

---

## 3. Six verdicts and what to do

| Verdict | Meaning | Recommended action |
|---|---|---|
| Healthy | Responding normally | No action (cause inference is suppressed while healthy) |
| Dialog Blocked (Clickable) | A dialog is blocking, but clickable | Switch to Revit, dismiss the dialog, then press Ctrl+S |
| Busy Computing / Possible Loop | Heavy long operation; likely to recover on its own | Arm rescue mode to auto-save on recovery |
| Suspected Deadlock | All windows (including dialogs) frozen | Arm rescue mode and watch for the recovery moment |
| Repeated hang | Also abnormal last time (same process within 24h) | Arm rescue and review cause inference |
| Startup Grace | Revit started less than 2 minutes ago | Wait; normal verdicts resume automatically |

---

## 4. Command line / automation

```powershell
# One-shot console report (no window)
powershell -NoProfile -ExecutionPolicy Bypass -File <tool dir>\check_revit_hang.ps1 -NoMenu
# JSON output (for programmatic use)
powershell ... -File check_revit_hang.ps1 -NoMenu -Json
# Headless rescue
powershell ... -File check_revit_hang.ps1 -Action Rescue -RescueMinutes 60
# Tunable parameters
-Samples 5 -IntervalSeconds 6 -BusyCpuCores 0.4 -StartupGraceSeconds 180 -ModelPath "D:\x\Project.rvt"
```

**Exit codes**: `0` healthy/not running - `2` dialog blocked - `3` busy computing - `4` suspected deadlock - `5` starting/unknown - `6` intermittent/repeated.

---

## 5. Deploying to another PC

Place `check_revit_hang.ps1` and `<launcher>.cmd` in the same folder (PowerShell 5.1 is built in; no install, no administrator rights). Point the desktop shortcut to the `.cmd`, or recreate the shortcut / double-click the `.cmd` on the new PC. The backup folder automatically follows the script location.

---

## 6. One-off recommendations beyond the tool

1. **Revit Options -> Save -> Number of backups saved = 10**: keeps 10 historical versions per save; the most valuable free safety net.
2. Input method: crash dump analysis showed Sogou IME injection as the top suspect; switch to Microsoft Pinyin and observe for 24 hours.
3. For Twinmotion, export `.udatasmith` files instead of using Direct Link live sync.
4. Install Studio/certified GPU drivers; if hangs persist, disable hardware acceleration for comparison.

---

## 7. FAQ

**Q: A black console flashes on double-click?** Normal - the script hides the console on startup and leaves only the dashboard.
**Q: Will double-clicking again open a second window?** No; single-instance logic activates the existing window.
**Q: Does rescue modify my original file?** Only Ctrl+S (the same as pressing Save yourself); the on-disk original is backed up beforehand and can be restored.
**Q: Why are the isolate-add-ins / disable-hardware-acceleration / memory-freeze buttons gone?** Removed under the read-only monitoring constraint; only "monitor + save on recovery" remains.
**Q: What if Revit crashes while rescue is running?** The status line reports that the process exited and the journal has been backed up; restart Revit and watch for the auto-recovery prompt.
