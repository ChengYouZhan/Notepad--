# Notepad--

不連網、不更新的 Windows 記事本替代品。

Notepad++因為外掛所以產生安全性問題，時常需要更新，阿我根本用不到巨集功能，所以只留了看文件的功能：一個單檔執行程式，沒有更新檢查、沒有帳號、沒有 AI、沒有任何連網功能。

![Notepad-- 畫面](docs/screenshot.png)

## 下載

到 [Releases](https://github.com/ChengYouZhan/Notepad--/releases/latest) 下載：

| 檔案 | 用途 |
| --- | --- |
| `Notepad--Setup.exe` | 安裝檔，可加入檔案右鍵選單和開始功能表 |
| `Notepad--.exe` | 免安裝版，下載後直接執行 |

需要 64 位元的 Windows 10 或 11（使用系統內建的 .NET Framework 4.8）。只在 Windows 11 上測試過。

程式沒有數位簽章，第一次執行時 Windows SmartScreen 可能會跳出警告。Release 頁面附有 SHA-256，可以用來核對下載的檔案。

## 功能

- **語法上色**：85 種語言，依副檔名自動判斷，也可以手動指定
- **分頁**：可一次拖入多個檔案；從檔案總管開啟的檔案會集中在同一個視窗
- **自動保留未儲存的內容**：關掉程式不會問你要不要存，下次開啟時分頁和內容都還在
- **編碼**：UTF-8、UTF-16、Big5、GBK、Shift-JIS、Latin-1，可轉換，也可用其他編碼重新開啟
- **換行格式**：CRLF、LF、CR，可轉換
- **尋找與取代**：支援區分大小寫、全字拼寫、正規表示式
- 深色模式、行號、自動換行、縮放、永遠在最上層
- 檔案被其他程式改過時會提醒

超過 30 MB 的檔案不上色，超過 100 MB 的檔案開啟前會先詢問。

## 安裝與解除安裝

執行 `Notepad--Setup.exe`，不需要系統管理員權限。程式會裝到 `%LOCALAPPDATA%\Programs\Notepad--`，不會更改你目前的預設程式。

在 Windows 11，右鍵選單的「用 Notepad-- 編輯」位於「顯示其他選項」裡，也可以按 `Shift` + 右鍵直接叫出。

要移除時，到 Windows 設定的「已安裝的應用程式」解除安裝。設定和未儲存的內容會保留在 `%APPDATA%\Notepad--`，不需要的話可以自行刪除。

## 快速鍵

| 按鍵 | 功能 |
| --- | --- |
| `Ctrl+N` / `Ctrl+T` | 新增分頁 |
| `Ctrl+O` | 開啟檔案 |
| `Ctrl+S` / `Ctrl+Shift+S` | 儲存 / 另存新檔 |
| `Ctrl+Alt+S` | 全部儲存 |
| `Ctrl+W` | 關閉分頁 |
| `Ctrl+Shift+T` | 重新開啟剛關閉的檔案 |
| `Ctrl+Tab` / `Ctrl+Shift+Tab` | 切換分頁 |
| `Ctrl+F` / `Ctrl+H` | 尋找 / 取代 |
| `F3` / `Shift+F3` | 找下一個 / 找上一個 |
| `Ctrl+G` | 移至行 |
| `Alt+Z` | 自動換行 |
| `Ctrl` + `+` / `-` / `0` | 放大 / 縮小 / 還原 |
| `F5` | 插入日期時間 |

## 自行建置

不需要安裝 Visual Studio，使用 Windows 內建的 C# 編譯器：

```bat
.\build.cmd
```

會產生 `Notepad--.exe` 和 `Notepad--Setup.exe`。執行測試：

```bat
.\tests\run.cmd
```

推送到 GitHub 時會自動編譯和測試。要出新版，先改 `src/Program.cs` 和 `setup/Setup.cs` 的版本號，再改寫 `RELEASE_NOTES.md` 並推送到 `main`；GitHub Actions 會準備好 release 草稿，由你手動發佈。

| 資料夾 | 內容 |
| --- | --- |
| `src` | 主程式 |
| `setup` | 安裝與解除安裝程式 |
| `tests` | 自動測試 |
| `third_party` | Scintilla 與 Lexilla（未修改） |

## 使用的元件

編輯核心與語法上色使用 Neil Hodgson 的 [Scintilla、Lexilla 與 SciTE](https://www.scintilla.org/) 設定檔，授權條款見 [License.txt](third_party/scintilla-5.7.0/License.txt)。
