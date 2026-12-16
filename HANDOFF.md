# HANDOFF

## 核心元資料 (Metadata)
- **Repository**：lianghao02/PaperSwitch
- **Branch**：main
- **Commit SHA**：`603e2ea`（`v4.9.0` 正式發布提交，涵蓋 `aa0154a` 縮小 PDF 容量與 `77d23e0` 更新器／COM／介面穩定修補）
- **Skill Version**：v1.0.0
- **Task Type**：RELEASE / HANDOFF
- **Local Path Hint**：09_PaperSwitch

---

## 目前狀態
可交付（`v4.9.0` 已於 2026-11-29 正式發布並推送至 `origin/main`：包含零外部相依三段強度「縮小 PDF 容量」、自動更新器中文路徑與防毒鎖檔回滾、PowerPoint 唯讀保護與窄視窗雙選項排版；全方案 147/147 測試通過、0 警告 0 錯誤）。

## 本輪目標
新增使用者可自選之「縮小 PDF 容量」功能，維持零外部套件／零防毒誤報風險與預設無損向量匯出原則：
1. 於 `ExportOptions` 新增 `CompressPdf`（預設關閉）與 `PdfCompressionLevel` 三段強度：**輕度（保留文字）**、**中度（掃描件推薦）**、**高度（體積最小）**，並提供即時白話說明文案。
2. 建立 `PdfCompressionService`：
   - 輕度：開啟 `PdfSharp` 最佳串流壓縮，安全重壓無遮罩之 RGB／灰階大圖（JPEG 與 Flate 點陣圖），完整保留向量文字與可選取搜尋能力。
   - 中度（150 DPI）／高度（110 DPI）：以 Windows 內建 `Windows.Data.Pdf` 依視覺尺寸（含旋轉與裁切）重新繪製為 JPEG 頁面，大幅縮小掃描件體積。
   - 全模式內建「不越壓越大」防呆，若壓縮後大於等於原成品即保留較小版本。
3. 整合至 `ExportCoordinator`（適用全部合併、選取合併、逐頁拆分與工作桌／燈箱右鍵匯出 PDF，PNG 圖片不套用），並於 `MainViewModel` 狀態列與 `GameDialog.ShowExportDone` 顯示壓縮前後大小與減少百分比。
4. 於 `MainWindow.xaml` 底部「成果匯出」列加入 `☐ 縮小 PDF 容量` 與強度下拉選單＋白話旁註，勾選才展開不佔空間。

## 基準與已確認事實 (Baseline & Confirmed Facts)
- 接手基準：Commit `4e14759`（`v4.8.1`，127/127 通過）➜ `aa0154a`（縮小 PDF 容量，133/133 通過）➜ `77d23e0` + `603e2ea`（`v4.9.0` 正式發布，**147/147 通過、0 警告、0 錯誤**）。
- 完整變更明細見 `CHANGELOG.md`（`v4.9.0` 節）。

## 已完成 (Completed)
- `dotnet-src/src/PaperSwitch/Models/ExportOptions.cs`：新增 `PdfCompressionLevel`、`CompressPdf`、`CompressionLevel`、`CompressionLevelIndex` 與 `CompressionLevelHint`。
- `dotnet-src/src/PaperSwitch/Services/PdfCompressionService.cs`：實作輕度保留文字壓縮、中／高度掃描件重壓、不放大保護與 `FormatFileSize`／`BuildCompressionNote`。
- `dotnet-src/src/PaperSwitch/Services/ExportCoordinator.cs` & `ViewModels/MainViewModel.cs`：整合背景壓縮流程至匯出管線並回報容量變化摘要。
- `dotnet-src/src/PaperSwitch/MainWindow.xaml`：於「PDF 加上頁碼」旁加入 `CompressPdfCheckBox`、`CompressionLevelComboBox` 與 `CompressionLevelHintText`。
- `dotnet-src/tests/PaperSwitch.Tests/PdfCompressionTests.cs` & `WpfSmokeTests.cs`：新增 6 項測試涵蓋輕度保留文字、中／高度旋轉頁壓縮、空白頁不放大保護、`ExportCoordinator` 端對端摘要與 STA 介面展開驗證。
- `README.md`：補充「縮小 PDF 容量」三段強度操作說明。

## 異動檔案 (Changed Files)
- dotnet-src/src/PaperSwitch/Models/ExportOptions.cs
- dotnet-src/src/PaperSwitch/Services/PdfCompressionService.cs
- dotnet-src/src/PaperSwitch/Services/ExportCoordinator.cs
- dotnet-src/src/PaperSwitch/ViewModels/MainViewModel.cs
- dotnet-src/src/PaperSwitch/MainWindow.xaml
- dotnet-src/tests/PaperSwitch.Tests/PdfCompressionTests.cs
- dotnet-src/tests/PaperSwitch.Tests/WpfSmokeTests.cs
- README.md
- HANDOFF.md

## 刻意未修改 (Do Not Do / Deliberately Omitted)
- 預設關閉 `CompressPdf` 且不寫入偏好檔，確保平常一鍵匯出維持原本 100% 無損向量合成。
- 未引入任何外部壓縮執行檔或 AGPL 套件（零防毒誤報與授權風險）。

## 尚未完成 (Remaining Work)
- **🔴 阻斷（必須修）**：無。
- **🟡 重要（當次修正）**：無。
- **🟢 改善建議（暫緩）**：後續若在實體高 DPI（125%/150%）或多款 Office 實機環境回報異常，再行開案處理。

## 驗證結果 (Validation)
### 已執行測試與結果
- `dotnet-src/scripts/qa.ps1`（`v4.9.0` 發布驗收）：**147/147 通過**（0 警告、0 錯誤，涵蓋壓縮、中文／鎖檔更新器、長條縮圖、單頁刪除與 960×720 雙選項回歸測試）。
- Windows PowerShell 5.1 與 PowerShell 7 `dotnet-src/scripts/test-launcher.ps1`：各 `8/8` 通過。
- `dotnet-src/scripts/build.ps1 -SelfContained -SingleFile`：完成 `PaperSwitch-v4.9.0-Standalone.exe` 單檔建置與中文路徑啟動驗證。
- `git diff --check`：通過（0 錯誤）。

## Git 狀態
- Commit：版本基線 `603e2ea`（`v4.9.0`；本輪治理文件修訂已提交並推送至 `origin/main`）
- Push：是
- Working Tree：Clean
- Branch：main

## 下一步建議動作 (Next Recommended Action)
目前 `v4.9.0` 進入維護模式，僅於實際 Bug 或明確需求時重開開發。
