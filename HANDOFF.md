# HANDOFF

## 核心元資料 (Metadata)
- **Repository**：lianghao02/PaperSwitch
- **Branch**：main
- **Commit SHA**：4e14759（基準標籤 v4.8.1；本輪 PDF 縮小容量功能尚未提交）
- **Skill Version**：v1.0.0
- **Task Type**：IMPROVE
- **Local Path Hint**：09_PaperSwitch

---

## 目前狀態
已提交並推送至 `main`（已完成零外部相依之三段強度「縮小 PDF 容量」功能、不越壓越大保護、容量前後對比摘要與完整回歸驗證；133/133 測試全數通過、全方案 0 警告 0 錯誤）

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
- 接手基準：Commit `4e14759`（`v4.8.1`），前期測試 127/127 通過、0 警告。
- 本輪新增 6 項測試後，全方案 **133/133 通過、0 警告、0 錯誤**。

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
- 未升版（仍維持 v4.8.1，僅提交功能至 `main`）。

## 尚未完成 (Remaining Work)
- **P1 (阻斷/必須)**：無。
- **P2 (重要/當次)**：無；功能已通過測試並推送至遠端。
- **P3 (改善建議/暫緩)**：無。

## 驗證結果 (Validation)
### 已執行測試與結果
- `pwsh -NoProfile -File dotnet-src/scripts/qa.ps1`：133／133 通過（0 警告、0 錯誤）。
- `pwsh -NoProfile -File dotnet-src/scripts/build.ps1`：成功建置標準 AppHost 版 `dist\publish\PaperSwitch.exe`（168 KB）。
- `pwsh -NoProfile -File dotnet-src/scripts/run.ps1 -ValidateOnly`：正確指向 `D:\Development\GitHub\09_PaperSwitch\dist\publish\PaperSwitch.exe`。
- 視覺快照覆核（`compress_options_open_v1.png`）：確認展開壓縮選項與白話旁註後底部匯出列對齊無截斷。
- `git diff --check`：通過（0 錯誤）。

## Git 狀態
- 基準 Commit：`4e14759`（`v4.8.1`）；本輪 9 個異動／新增檔案已提交並推送至 `origin/main`（最新 Commit 以 `git rev-parse HEAD` 為準）。
- Push：是。
- Branch：main。

## 下一步建議動作 (Next Recommended Action)
目前功能已於 `main` 上線；若之後需要對外發布新版獨立單檔執行檔（例如 `v4.9.0`），再依 Release 流程升版打包即可。
