# 更新记录 / 更新紀錄 / 更新履歴 / Changelog

## 3.1.2 (2026-12-28)

- 修复：「其他游戏文件夹」里包含 Steam 库时，可能认不出里面游戏的反作弊。
- 修复：「其他游戏文件夹」选了整个盘（如 `D:\`）时，游戏启动后不会调整。Windows 所在的盘除外。
- 修复：更新后新版启动失败时，偶尔没能换回旧版。
- 游戏的原始设置多存一份，文件因断电等原因损坏时会自动恢复。

---

- 修正：「其他遊戲資料夾」裡包含 Steam 遊戲庫時，可能認不出裡面遊戲的反作弊。
- 修正：「其他遊戲資料夾」選了整個磁碟（如 `D:\`）時，遊戲啟動後不會調整。Windows 所在的磁碟除外。
- 修正：更新後新版啟動失敗時，偶爾沒能換回舊版。
- 遊戲的原始設定多存一份，檔案因斷電等原因損壞時會自動恢復。

---

- 修正：「その他のゲームフォルダー」の中に Steam ライブラリがあると、そのゲームのアンチチートを認識できないことがありました。
- 修正：「その他のゲームフォルダー」にドライブ全体（`D:\` など）を選ぶと、起動したゲームが調整されませんでした。Windows のあるドライブは対象外です。
- 修正：更新後に新しいバージョンが起動しないとき、まれに元のバージョンに戻せないことがありました。
- ゲームの元の設定をもう 1 部保存し、停電などでファイルが壊れたときは自動で復元します。

---

- Fixed: if a folder under "Other game folders" contained a Steam library, the anti-cheat of its games could be missed.
- Fixed: if a whole drive such as `D:\` was added under "Other game folders", its games were not adjusted after they started. The Windows drive is still left out.
- Fixed: if a new version did not start after an update, the old one was sometimes not put back.
- The original settings of the games are stored twice, and restored automatically if the file is damaged, e.g. by a power failure.

## 3.1.1 (2026-12-28)

- 修复：游戏设置写入失败或中途被打断后，还原时可能回不到最初的设置。
- 修复：从 1.3.2 安装版更新时如果中途出错，下次启动会用旧数据盖掉新的设置。现在会接着做完。
- 能识别 EA 的反作弊，不会改动这类游戏的窗口。设置文件保存到一半时出错，也不会损坏。
- 「全部还原并退出」有一步失败时，其他步骤照常完成，并说明原因。关闭游戏时不再短暂卡住，游戏列表会显示最新状态。

---

- 修正：遊戲設定寫入失敗或中途被中斷後，還原時可能回不到最初的設定。
- 修正：從 1.3.2 安裝版更新時如果中途出錯，下次啟動會用舊資料蓋掉新的設定。現在會接著做完。
- 能識別 EA 的反作弊，不會改動這類遊戲的視窗。設定檔儲存到一半時出錯，也不會損壞。
- 「全部還原並結束」有一步失敗時，其他步驟照常完成，並說明原因。關閉遊戲時不再短暫卡住，遊戲清單會顯示最新狀態。

---

- 修正：ゲームの設定の書き込みに失敗したり途中で中断したりすると、元の設定に戻せないことがありました。
- 修正：1.3.2 のインストール版からの更新が途中で失敗すると、次回の起動時に新しい設定が古いデータで上書きされていました。今後は続きから処理します。
- EA のアンチチートを認識し、対象ゲームのウィンドウには触れないようになりました。設定ファイルは、保存中に問題が起きても壊れません。
- 「すべて元に戻して終了」の一部が失敗しても、残りの処理を続け、理由を表示します。ゲーム終了時に一瞬固まる問題を修正し、ゲーム一覧に最新の状態が表示されるようになりました。

---

- Fixed: after a game's settings could not be written, or writing was interrupted, restoring could miss the original settings.
- Fixed: if the update from an installed 1.3.2 failed halfway, the next start replaced newer settings with the old data. It now continues where it stopped.
- EA's anti-cheat is recognized, and the windows of those games are left alone. Settings files are no longer damaged if something goes wrong while saving.
- If one step of "Undo everything and exit" fails, the others are still completed and the reason is shown. Closing a game no longer causes a short freeze, and the game list shows the latest state.

## 3.1.0 (2026-12-24)

- 「当前游戏」面板何时自动显示，现在可以在设置里选：总是自动显示、只对初次设置的游戏自动显示、不自动显示。更新后，原来的选择会保留。
- 面板底部的勾选改为只管当前这个游戏，并优先于设置里的选择。

---

- 「目前遊戲」面板何時自動顯示，現在可以在設定裡選：總是自動顯示、只對初次設定的遊戲自動顯示、不自動顯示。更新後，原來的選擇會保留。
- 面板底部的勾選改為只管目前這個遊戲，並優先於設定裡的選擇。

---

- 「現在のゲーム」パネルを自動で表示するタイミングを、設定で選べるようになりました：常に自動で表示、初めて設定するゲームのみ自動で表示、自動で表示しない。更新後も、これまでの選択は引き継がれます。
- パネルの一番下のチェックは、現在のゲームだけに適用されるようになりました。設定での選択よりも優先されます。

---

- You can now choose in the settings when the "Current game" panel opens by itself: always, only when a game is new, or never. Your previous choice is kept when you update.
- The checkbox at the bottom of the panel now applies only to the current game and takes priority over the settings.

## 3.0.0 (2026-12-24)

- 用 C# 重写了整个工具，功能和操作不变，窗口打开更快。更新后，原来的设置都会保留。
- 第一次使用时，会先说明要改什么，点「开始」后才设置游戏。工具已在运行时再次双击，会直接打开「当前游戏」面板。
- 「全部还原并退出」会把显卡设置改回每个游戏原来的值，不再一律改成「由 Windows 决定」（从这一版开始记录原来的值）。最早的显卡备份会一直保留。
- 修复：在面板里改过大小的游戏，还原时回不到最初的设置；面板自动弹出时会抢走游戏的键盘操作；窗口移到小屏幕再移回来后变小。
- 自己添加的文件夹里，如果游戏又按厂商等分了文件夹，现在能认出每个游戏。能识别网易的反作弊 NEAC，不会改动这类游戏的窗口。
- 从下一次更新开始，新版如果无法启动，会自动换回旧版。日志不再写出 Windows 用户文件夹的名字。

---

- 以 C# 重寫了整個工具，功能和操作不變，視窗開啟更快。更新後，原本的設定都會保留。
- 第一次使用時，會先說明要改什麼，按「開始」後才設定遊戲。工具已在執行時再按兩下，會直接開啟「目前遊戲」面板。
- 「全部還原並結束」會把顯示卡設定改回每個遊戲原本的值，不再一律改成「由 Windows 決定」（從這一版開始記錄原本的值）。最早的顯示卡備份會一直保留。
- 修正：在面板裡改過大小的遊戲，還原時回不到最初的設定；面板自動跳出時會搶走遊戲的鍵盤操作；視窗移到小螢幕再移回來後變小。
- 自己加入的資料夾裡，如果遊戲又依廠商等分了資料夾，現在能認出每個遊戲。能識別網易的反作弊 NEAC，不會更動這類遊戲的視窗。
- 從下一次更新開始，新版如果無法啟動，會自動換回舊版。記錄不再寫出 Windows 使用者資料夾的名稱。

---

- ツール全体を C# で作り直しました。機能と操作はそのままで、ウィンドウが速く開きます。更新後も設定はそのまま残ります。
- 初めて使うときは、変更する内容を先に説明し、「開始」を押してからゲームを設定します。起動中にもう一度ダブルクリックすると、「現在のゲーム」パネルが開きます。
- 「すべて元に戻して終了」は、GPU の設定を一律に「Windows が決定」にするのではなく、ゲームごとの元の値に戻します（元の値はこのバージョンから記録します）。最初の GPU バックアップは削除されません。
- 修正：パネルでサイズを変えたゲームが最初の設定に戻らない、パネルが自動で開くときにゲームのキー操作を奪う、小さいモニターへ移して戻すとウィンドウが小さいままになる。
- 自分で追加したフォルダーの中で、ゲームがメーカー別などに分かれていても、それぞれのゲームを見分けます。NetEase のアンチチート NEAC も検出し、そのゲームのウィンドウは変更しません。
- 次回の更新から、新しいバージョンが起動できない場合は自動で元のバージョンに戻ります。ログに Windows のユーザーフォルダー名を書かなくなりました。

---

- The whole tool was rewritten in C#. It works the same way, and its windows open faster. Your settings are kept when you update.
- At the first start, the tool explains what it changes and sets up the games only after you click Start. Double-clicking it while it is running opens the "Current game" panel.
- "Undo everything and exit" returns the GPU setting of each game to its own original value instead of "Let Windows decide" (original values are recorded from this version on). The first GPU backup is always kept.
- Fixed: games resized in the panel did not return to their original settings; the panel took the keyboard away from the game when it opened by itself; a window stayed small after moving to a smaller monitor and back.
- In folders you added yourself, games that are grouped further, for example by maker, are now recognized one by one. NetEase's anti-cheat NEAC is recognized, and the windows of such games are left alone.
- From the next update on, the previous version is put back if a new one does not start. The log no longer contains the name of your Windows user folder.

## 2.1.0 (2026-12-22)

- 「当前游戏」面板能认出 RPG Maker XP 游戏：它们的画面大小固定，放大窗口只会出现黑边，所以停用大小选项，并提示改用 Magpie。
- 面板新增「游戏原始大小」按钮，把窗口改回游戏自己的大小。「恢复默认」改名为「清除记住的大小」。

---

- 「目前遊戲」面板能認出 RPG Maker XP 遊戲：它們的畫面大小固定，放大視窗只會出現黑邊，所以停用大小選項，並提示改用 Magpie。
- 面板新增「遊戲原始大小」按鈕，把視窗改回遊戲自己的大小。「恢復預設」改名為「清除記住的大小」。

---

- 「現在のゲーム」パネルが RPG Maker XP のゲームを見分けるようになりました。画面サイズが固定で、ウィンドウを広げても黒い余白が増えるだけなので、サイズ変更を無効にし、Magpie を案内します。
- パネルに「ゲーム本来のサイズ」ボタンを追加しました。ウィンドウをゲーム自身のサイズに戻します。「既定に戻す」は「記憶したサイズを消去」に変わりました。

---

- The "Current game" panel recognizes RPG Maker XP games. Their picture size is fixed and a larger window only adds black borders, so the size options are off and the panel suggests Magpie.
- The panel has a new button, "Game's own size", which sets the window back to the size of the game itself. "Use default" is now "Forget size".

## 2.0.0 (2026-12-22)

- 只剩一个 WindowKitty.exe，不用安装，不再依赖 Windows 即将淘汰的 VBScript。
- 不安装也能开机自动启动（在设置里打开）。
- 「恢复游戏原设置并退出」改名为「全部还原并退出」，会同时关闭开机自动启动。
- 注意：旧版本不能自动更新到 2.0.0，请下载后双击 WindowKitty。安装过的，设置会自动搬过来，旧程序会移除；免安装版请先退出旧版，再把旧的 data 文件夹复制过来。

---

- 只剩一個 WindowKitty.exe，不用安裝，不再依賴 Windows 即將淘汰的 VBScript。
- 不安裝也能開機自動啟動（在設定裡開啟）。
- 「恢復遊戲原設定並結束」改名為「全部還原並結束」，會同時關閉開機自動啟動。
- 注意：舊版本不能自動更新到 2.0.0，請下載後按兩下 WindowKitty。安裝過的，設定會自動搬過來，舊程式會移除；免安裝版請先結束舊版，再把舊的 data 資料夾複製過來。

---

- WindowKitty.exe ひとつになりました。インストールは不要で、Windows で廃止予定の VBScript も使いません。
- インストールしなくても、Windows と同時に起動できます（設定でオンにします）。
- 「ゲームの設定を元に戻して終了」は「すべて元に戻して終了」に変わり、自動起動もオフにします。
- ご注意：旧バージョンから 2.0.0 へは自動更新できません。ダウンロードして WindowKitty をダブルクリックしてください。インストール済みの場合は設定が自動で引き継がれ、古いプログラムは削除されます。インストールせずに使っていた場合は、古いほうを終了し、古い data フォルダーをコピーしてください。

---

- There is only one WindowKitty.exe now. Nothing has to be installed, and VBScript, which Windows is phasing out, is no longer needed.
- It can start with Windows without being installed (turn it on in the settings).
- "Restore games and exit" is now "Undo everything and exit" and also turns off starting with Windows.
- Please note: older versions cannot update to 2.0.0 by themselves. Download it and double-click WindowKitty. If you had installed it, your settings are taken over and the old program is removed. If you used it without installing, exit the old version and copy its data folder first.

## 1.3.2 (2026-12-22)

- 压缩包里的文件现在都放在 WindowKitty 文件夹里，解压到当前文件夹也不会散开。
- 注意：这一版和旧版本的自动更新不兼容，在 1.3.0 和 1.3.1 里点「更新」不会成功。建议直接下载并安装这个最新版，以后就可以正常自动更新。已安装的用户，设置会保留。

---

- 壓縮檔裡的檔案現在都放在 WindowKitty 資料夾裡，解壓縮到目前資料夾也不會散開。
- 注意：這一版和舊版本的自動更新不相容，在 1.3.0 和 1.3.1 裡點「更新」不會成功。建議直接下載並安裝這個最新版，以後就可以正常自動更新。已安裝的使用者，設定會保留。

---

- ZIP 内のファイルを WindowKitty フォルダーにまとめました。その場に展開してもファイルが散らばりません。
- ご注意：このバージョンは旧バージョンの自動更新に対応していないため、1.3.0 と 1.3.1 で更新ボタンを押しても更新できません。最新版を直接ダウンロードしてインストールしてください。次回からは自動更新できます。インストール済みの場合、設定はそのまま残ります。

---

- The files in the ZIP are now in one WindowKitty folder, so they stay together wherever it is extracted.
- Please note: this version is not compatible with the automatic update of older versions, so "Update" in 1.3.0 and 1.3.1 does not work. Please download and install this latest version directly. Automatic updates work again after that. If the tool is installed, your settings are kept.

## 1.3.1 (2026-12-22)

- 有新版本时，可以直接在提醒窗口里展开查看更新内容，不用打开网页。

---

- 有新版本時，可以直接在提醒視窗裡展開檢視更新內容，不用開啟網頁。

---

- 新しいバージョンの更新内容を、Web ページを開かずに通知ウィンドウ内で確認できるようになりました。

---

- What's new in a version can be read in the update window, without opening a web page.

## 1.3.0 (2026-12-22)

- 启动时会检查有没有新版本，有就询问是否更新；同意后自动下载、安装并重启，设置会保留。可以在设置里关闭检查。
- 界面整理：「当前游戏」面板先显示结果；游戏列表更清楚，把窗口模式移到游戏名旁边；设置重新归类。设置里增加 GitHub 页面链接。

---

- 啟動時會檢查有沒有新版本，有就詢問是否更新；同意後自動下載、安裝並重新啟動，設定會保留。可以在設定裡關閉檢查。
- 介面整理：「目前遊戲」面板先顯示結果；遊戲清單更清楚，把視窗模式移到遊戲名稱旁邊；設定重新分類。設定裡增加 GitHub 頁面連結。

---

- 起動時に新しいバージョンを確認し、あれば更新するかどうかを尋ねます。同意すると自動でダウンロード、インストール、再起動し、設定はそのまま残ります。確認は設定でオフにできます。
- 画面を整理しました。「現在のゲーム」パネルは結果を先に表示し、ゲーム一覧は見やすくなり、設定の分類を見直しました。設定に GitHub ページへのリンクを追加しました。

---

- The tool looks for a new version at startup and asks whether to update. If you agree, it downloads, installs and restarts by itself, and your settings are kept. The check can be turned off in the settings.
- Tidier windows: the "Current game" panel shows the result first, the game list is easier to read, and the settings are grouped anew. The settings have a link to the GitHub page.

## 1.2.2 (2026-12-22)

- 修复：在面板里保存的窗口大小，下次启动游戏时可能没有自动应用。现在启动后约 2 秒就会应用，点开面板不会打断它；游戏没有反应或自己改回去时会多试几次。

---

- 修正：在面板裡儲存的視窗大小，下次啟動遊戲時可能沒有自動套用。現在啟動後約 2 秒就會套用，點開面板不會打斷它；遊戲沒有反應或自己改回去時會多試幾次。

---

- 修正：パネルで保存したウィンドウサイズが、次回のゲーム起動時に反映されないことがありました。起動の約 2 秒後に反映され、パネルを操作しても中断されません。ゲームが応答しない場合や元のサイズに戻す場合は、数回やり直します。

---

- Fixed: a window size saved in the panel was sometimes not used at the next start of the game. It is now set about 2 seconds after the start, clicking the panel no longer interrupts it, and it is tried again if the game does not react or changes the size back.

## 1.2.1 (2026-12-20)

- 设置窗口标题、托盘图标提示和日志里显示版本号，并附上更新记录。

---

- 設定視窗標題、托盤圖示提示和日誌裡顯示版本號，並附上更新紀錄。

---

- 設定ウィンドウのタイトル、トレイアイコンのヒント、ログにバージョンを表示し、更新履歴を追加しました。

---

- The version is shown in the settings window title, the tray icon tooltip and the log, and this changelog is included.

## 1.2.0 (2026-12-20)

- 设置里可以选游戏在哪块屏幕上打开：外接显示器（自动）、主屏幕，或指定某块显示器。
- 有三块以上屏幕时，面板的「移到另一块屏幕」会让你选择要移到哪块。

---

- 設定裡可以選遊戲在哪個螢幕上開啟：外接顯示器（自動）、主螢幕，或指定某個顯示器。
- 有三個以上螢幕時，面板的「移到另一個螢幕」會讓你選擇要移到哪個。

---

- ゲームを開くモニターを設定で選べるようになりました：外部モニター（自動）、メインモニター、または特定のモニター。
- モニターが 3 台以上のとき、パネルの「別のモニターへ移動」で移動先を選べます。

---

- You can choose in the settings where games open: the external monitor (automatic), the primary screen, or a given monitor.
- With three or more monitors, "Move to other monitor" in the panel lets you choose the monitor.

## 1.1.0 (2026-12-20)

- 设置里可以关闭「自动让游戏使用独显」，关闭后已设置的游戏保持不变。

---

- 設定裡可以關閉「自動讓遊戲使用獨立顯卡」，關閉後已設定的遊戲保持不變。

---

- 「ゲームに高パフォーマンス GPU を自動で割り当てる」を設定でオフにできます。設定済みのゲームはそのままです。

---

- The high-performance GPU can now be turned off in the settings. Games set up already stay as they are.

## 1.0.0 (2026-12-20)

- 首个版本。

---

- 首個版本。

---

- 最初のバージョン。

---

- First release.
