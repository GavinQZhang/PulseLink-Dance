using System;
using System.Collections.Generic;
using PulseLink.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace PulseLink.UnityUI
{
    public sealed partial class PulseLinkView
    {
        public event Action<string> ActionRequested;
        public event Action<int> SongSelected, DifficultySelected, PairingEndpointSelected;
        public event Action<string, int> SettingChanged;
        public event Action ButtonClicked, ResultTick, DuelVictory;
        public event Action<SoloResultFeedback.TrophyTier> ResultFinished;

        readonly VisualElement shell, header, content, home, library, game, result, modal;
        readonly VisualElement[] panels, difficultyButtons = new VisualElement[3], tutorialCards = new VisualElement[4];
        readonly StagePanel[] stages = new StagePanel[2];
        readonly Texture2D stageEdgeGradient = CreateEdgeGradient();
        readonly Button single, dual, begin, resume, restart, retry, reconnect, pause;
        readonly HomeMotion homeMotion;
        readonly SoloResultFeedback soloResult;
        readonly DuelResultFeedback duelResult;
        readonly Label duelOutcome;
        readonly Button[] choosePhone = new Button[2], calibrate = new Button[2], filters = new Button[3];
        readonly Button[] habitTrain = new Button[2], habitMode = new Button[2];
        readonly Button habitRetry, habitDone, tutorialDeviceList;
        readonly Label habitDevice, habitPrompt, habitStatus;
        readonly VisualElement habitProgress;
        readonly Label input, devices, status, selectedInfo, setupInfo, selectionInfo, tutorialInfo;
        readonly Label time, gameMode, gameTitle, pauseReason, calibrationInfo, deleteName, resultTitle, resultNotice, countdownLabel;
        readonly Label pairAddress, pairPin, pairingQrUnavailable, shopMessage;
        readonly Button copyPairingPin;
        readonly DropdownField pairingNetwork;
        readonly Image pairingQrImage;
        string[] shownPairingEndpoints;
        readonly Label[] deviceState = new Label[2], deviceInfo = new Label[2];
        readonly Label[] resultPlayer = new Label[2];
        readonly ResultMetrics[] resultDetails = new ResultMetrics[2];
        readonly VisualElement[] resultCards = new VisualElement[2];
        readonly VisualElement[] calibrationProgress = new VisualElement[2];
        readonly VisualElement progress;
        readonly ScrollView songs;
        readonly TextField search;
        readonly IntegerField bpm;
        readonly Label libraryTitle;
        PulseLinkUiState state = new PulseLinkUiState();
        PulseLinkSongView[] shownSongs;
        int filter, shownSelection = -2;
        bool selectForRound;
        string searchTerm = "", overlay = "", page = "Home";
        static readonly string[] Actions = { "下挥", "右挥", "左挥", "上挥" };
        static readonly string[] Symbols = { "↓", "→", "←", "↑" };
        static readonly string[] Keys = { "S / ↓", "D / →", "A / ←", "W / ↑" };
        static readonly string[] Directions = { "从下方入场", "从右侧入场", "从左侧入场", "从上方入场" };
        static readonly string[] PhoneMoves = { "向下短促平移", "向右短促平移", "向左短促平移", "向上短促平移" };
        static readonly string[] DifficultyNames = { "简单", "中等", "困难" };

        public PulseLinkView(VisualElement root, int[] settings, string[] resolutions)
        {
            root.Clear();
            root.style.flexGrow = 1;
            var layout = Resources.Load<VisualTreeAsset>("PulseLinkHome");
            if (layout == null || layout.importedWithErrors)
                throw new InvalidOperationException("无法加载首页布局 PulseLinkHome.uxml，请在 Unity Console 检查导入错误。");
            layout.CloneTree(root);
            shell = HomeElement<VisualElement>(root, "PulseLinkRoot");
            shell.RegisterCallback<GeometryChangedEvent>(evt =>
            {
                shell.EnableInClassList("compact", evt.newRect.width < 1050);
                shell.EnableInClassList("short", evt.newRect.height < 770);
            });

            header = HomeElement<VisualElement>(shell, "Header");
            content = HomeElement<VisualElement>(shell, "Content");
            home = HomeElement<VisualElement>(content, "HomePage");
            status = HomeElement<Label>(shell, "Status");
            single = BindHomeButton("SingleMode", "Single");
            dual = BindHomeButton("DualMode", "Dual");
            homeMotion = new HomeMotion(HomeElement<VisualElement>(home, "HomeMotionLayer"));
            SetIcon(HomeElement<Button>(home, "Shop"), "ShopCart", "商店");
            SetIcon(HomeElement<Button>(home, "NavSettings"), "Settings", "设置");
            SetIcon(HomeElement<Button>(home, "ExitGame"), "Exit", "退出");
            var coin = Resources.Load<Texture2D>("Feedback/Icons/Coin");
            if (coin != null)
            {
                var label = HomeElement<Label>(home, "CurrencyLabel");
                label.parent.Insert(label.parent.IndexOf(label), new Image { image = coin, pickingMode = PickingMode.Ignore, name = "CurrencyIcon" });
                label.parent.Q("CurrencyIcon").AddToClassList("home-coin");
            }
            // The title-bar home shortcut can be removed; the library has its own Back button.
            BindHomeButton("NavHome", "Home", required: false);
            BindHomeButton("NavLibrary", "Library");
            BindHomeButton("NavConnection", "Connection");
            BindHomeButton("NavSettings", "Settings");
            BindHomeButton("ExitGame", "Exit");
            BindHomeButton("Shop", "Shop");
            BindHomeButton("InputMode", "Input");
            BindHomeButton("TutorialButton", "Tutorial");
            input = HomeElement<Label>(home, "InputModeLabel");
            devices = HomeElement<Label>(home, "ConnectedCount");

            library = Element("LibraryPage", "library grow");
            content.Add(library);
            var libraryHead = Element("LibraryHeading", "row library-head");
            library.Add(libraryHead);
            var titleBlock = Element("LibraryTitle", "grow");
            libraryHead.Add(titleBlock);
            libraryTitle = Text("曲库", "page-title");
            titleBlock.Add(libraryTitle);
            selectionInfo = Text("", "muted");
            titleBlock.Add(selectionInfo);
            libraryHead.Add(Button("随机选曲", "RandomButton", "Random", "secondary"));
            libraryHead.Add(Button("＋ 导入音乐", "ImportButton", "Import", "secondary"));
            var libraryBack = Button("返回", "LibraryBack", "Home", "quiet");
            SetIcon(libraryBack, "Back", "返回首页");
            libraryHead.Add(libraryBack);
            var libraryBody = Element("LibraryBody", "row library-body grow");
            library.Add(libraryBody);
            var table = Element("SongTable", "table grow");
            libraryBody.Add(table);
            var tools = Element("SongTools", "row song-tools");
            table.Add(tools);
            string[] filterNames = { "全部", "已导入", "收藏" };
            for (int i = 0; i < filters.Length; i++)
            {
                int index = i;
                filters[i] = MakeButton(filterNames[i], "Filter" + i, () => { filter = index; RefreshSongs(); }, "filter");
                tools.Add(filters[i]);
            }
            tools.Add(Element("FilterGap", "grow"));
            search = new TextField { name = "SongSearch", tooltip = "输入曲名搜索" };
            search.AddToClassList("song-search");
            search.textEdition.placeholder = "搜索曲名";
            search.RegisterValueChangedCallback(evt => { searchTerm = evt.newValue.Trim(); RefreshSongs(); });
            tools.Add(search);
            var columns = Element("SongColumns", "row columns");
            table.Add(columns);
            columns.Add(Text("曲名", "grow"));
            columns.Add(Text("时长", "duration-col"));
            columns.Add(Text("操作", "action-col"));
            songs = new ScrollView(ScrollViewMode.Vertical) { name = "SongList" };
            songs.AddToClassList("grow");
            table.Add(songs);
            var selection = Element("SelectionSide", "selection");
            libraryBody.Add(selection);
            selection.Add(Text("当前曲目", "muted small"));
            selectedInfo = Text("", "selection-title wrap");
            selection.Add(selectedInfo);
            setupInfo = Text("", "muted wrap", "ChartInfo");
            selection.Add(setupInfo);
            var difficulties = Element("DifficultyButtons", "row difficulties");
            selection.Add(difficulties);
            for (int i = 0; i < DifficultyNames.Length; i++)
            {
                int index = i;
                difficultyButtons[i] = MakeButton(DifficultyNames[i], "Difficulty" + i, () => DifficultySelected?.Invoke(index), "secondary grow");
                difficulties.Add(difficultyButtons[i]);
            }
            selection.Add(Element("SelectionGap", "grow"));
            begin = Button("开始演奏", "StartButton", "Start", "primary");
            selection.Add(begin);

            game = Element("GamePage", "game grow");
            content.Add(game);
            var gameHeader = Element("GameHeader", "row game-header");
            game.Add(gameHeader);
            pause = Button("暂停", "PauseButton", "Pause", "secondary");
            SetIcon(pause, "Pause", "暂停");
            gameHeader.Add(pause);
            time = Text("剩余  0:00", "time", "RemainingTime");
            gameHeader.Add(time);
            gameHeader.Add(Element("GameGap", "grow"));
            gameTitle = Text("", "round-title");
            gameHeader.Add(gameTitle);
            gameMode = Text("", "mode-chip");
            gameHeader.Add(gameMode);
            var split = Element("SplitStage", "row split grow");
            game.Add(split);
            for (int i = 0; i < stages.Length; i++)
            {
                stages[i] = new StagePanel(i, stageEdgeGradient);
                split.Add(stages[i].Root);
            }
            progress = AddProgress(game, "SongProgress", "progress");

            result = Element("ResultPage", "result grow");
            content.Add(result);
            resultTitle = Text("演奏完成", "page-title wrap", "ResultTitle");
            result.Add(resultTitle);
            duelOutcome = Text("", "duel-outcome pixel-cn", "DuelOutcome");
            result.Add(duelOutcome);
            var cards = Element("ResultCards", "row result-cards");
            result.Add(cards);
            for (int i = 0; i < resultCards.Length; i++)
            {
                resultCards[i] = Element("ResultPlayer" + i, "result-card grow");
                cards.Add(resultCards[i]);
                resultPlayer[i] = Text("", "section-title", "ResultPlayerName" + i);
                resultDetails[i] = new ResultMetrics(i);
                resultCards[i].Add(resultPlayer[i]);
                resultCards[i].Add(resultDetails[i].Root);
            }
            duelResult = new DuelResultFeedback(resultCards, duelOutcome);
            duelResult.TickRequested += () => ResultTick?.Invoke();
            duelResult.Victory += () => DuelVictory?.Invoke();
            soloResult = new SoloResultFeedback();
            soloResult.TickRequested += () => ResultTick?.Invoke();
            soloResult.Finished += tier => ResultFinished?.Invoke(tier);
            resultCards[0].Insert(1, soloResult.Root);
            resultNotice = Text("", "muted wrap");
            result.Add(resultNotice);
            var resultsActions = Element("ResultActions", "row result-actions");
            result.Add(resultsActions);
            retry = Button("再来一次", "Retry", "Restart", "primary");
            var resultHome = Button("返回", "ResultHome", "Home", "secondary");
            SetIcon(resultHome, "Back", "返回首页", caption: "返回");
            resultsActions.Add(resultHome);
            resultsActions.Add(retry);

            modal = Element("Modal", "modal");
            shell.Add(modal);

            var inputPanel = Panel("InputPanel", "选择输入方式", "small-dialog");
            inputPanel.Add(Text("用键盘直接开始，或连接手机进行体感演奏。", "muted wrap"));
            var choices = Element("InputChoices", "row input-choices");
            inputPanel.Add(choices);
            choices.Add(Choice("键盘", "方向键或 W A S D", "KeyboardInput", "UseKeyboard"));
            choices.Add(Choice("手机体感", "局域网连接 · 支持两台", "PhoneInput", "UsePhone"));

            var tutorial = Panel("TutorialPanel", "新手教程");
            tutorialInfo = Text("", "muted wrap");
            tutorial.Add(tutorialInfo);
            var demoCards = Element("TutorialCards", "row tutorial-cards");
            tutorial.Add(demoCards);
            for (int i = 0; i < tutorialCards.Length; i++)
            {
                var card = Element("TutorialAction" + i, "tutorial-card grow lane-" + i);
                tutorialCards[i] = card;
                demoCards.Add(card);
                card.Add(Text(Symbols[i], "tutorial-symbol"));
                card.Add(Text(Actions[i], "section-title"));
                card.Add(Text(Directions[i], "muted small"));
                card.Add(Text("", "tutorial-command wrap", "Command"));
                card.Add(Text("", "muted small", "Practice"));
            }
            var tutorialActions = Element("TutorialActions", "row dialog-actions");
            tutorial.Add(tutorialActions);
            tutorialActions.Add(Button("连接手机", "TutorialConnect", "TutorialConnection", "quiet"));
            tutorialDeviceList = Button("可选：四向习惯校准", "TutorialHabits", "TutorialConnection", "secondary");
            tutorialActions.Add(tutorialDeviceList);
            tutorialActions.Add(Button("跳过教程", "TutorialSkip", "DoneTutorial", "secondary"));
            tutorialActions.Add(Button("完成", "TutorialDone", "DoneTutorial", "primary"));

            var connectionPanel = Panel("ConnectionPanel", "连接手机");
            var connectionBody = Element("ConnectionBody", "row connection-body");
            connectionPanel.Add(connectionBody);
            var instructions = Element("Instructions", "instructions grow");
            connectionBody.Add(instructions);
            instructions.Add(Text("手机和电脑连同一 Wi-Fi 或热点。在手机控制器内扫码，选择 1 号或 2 号设备位，再点连接。", "muted wrap"));
            pairingNetwork = new DropdownField { name = "PairingNetwork", tooltip = "选择手机可以访问的电脑网卡地址" };
            pairingNetwork.AddToClassList("pair-network");
            pairingNetwork.RegisterValueChangedCallback(_ => PairingEndpointSelected?.Invoke(pairingNetwork.index));
            instructions.Add(pairingNetwork);
            pairingQrImage = new Image { name = "PairingQrImage", scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
            pairingQrImage.AddToClassList("pair-qr");
            instructions.Add(pairingQrImage);
            pairingQrUnavailable = Text("当前无法生成二维码，请使用手动连接。", "muted small wrap", "PairingQrUnavailable");
            instructions.Add(pairingQrUnavailable);
            pairAddress = Text("", "address wrap", "PairingIP");
            instructions.Add(pairAddress);
            pairPin = Text("", "pin", "PairingPin");
            instructions.Add(pairPin);
            copyPairingPin = Button("复制配对码", "CopyPin", "CopyPin", "secondary");
            instructions.Add(copyPairingPin);
            var phoneList = Element("PhoneList", "phone-list grow");
            connectionBody.Add(phoneList);
            for (int i = 0; i < deviceState.Length; i++)
            {
                var row = Element("Device" + (i + 1), "device-card");
                phoneList.Add(row);
                var rowTitle = Element("DeviceTitle" + i, "row");
                row.Add(rowTitle);
                rowTitle.Add(Text("手机 " + (i + 1), "section-title grow"));
                deviceState[i] = Text("", "device-state");
                rowTitle.Add(deviceState[i]);
                deviceInfo[i] = Text("", "muted small wrap");
                row.Add(deviceInfo[i]);
                calibrationProgress[i] = AddProgress(row, "CalibrationProgress" + i, "progress calibration-progress");
                calibrate[i] = Button("重测静止基线", "Calibrate" + (i + 1), "Calibrate:" + (i + 1), "quiet");
                row.Add(calibrate[i]);
                habitTrain[i] = Button("校准四向习惯", "HabitTrain" + (i + 1), "HabitTrain:" + (i + 1), "secondary");
                row.Add(habitTrain[i]);
                habitMode[i] = Button("切换到默认识别", "HabitMode" + (i + 1), "HabitMode:" + (i + 1), "quiet");
                row.Add(habitMode[i]);
            }

            var settingsPanel = Panel("SettingsPanel", "设置", "settings-dialog");
            var settingsScroll = new ScrollView(ScrollViewMode.Vertical) { name = "SettingsScroll" };
            settingsScroll.AddToClassList("settings-scroll");
            settingsPanel.Add(settingsScroll);
            AddSlider(settingsScroll, "主界面音量", "MenuVolume", 0, 100, settings[0], "%");
            AddSlider(settingsScroll, "游戏音量", "GameVolume", 0, 100, settings[1], "%");
            AddSlider(settingsScroll, "音效音量", "EffectsVolume", 0, 100, settings[2], "%");
            AddSlider(settingsScroll, "手机振动强度", "Vibration", 0, 100, settings[3], "%");
            AddSlider(settingsScroll, "判定补偿", "Offset", -300, 300, settings[4], " ms");
            AddSlider(settingsScroll, "体感灵敏度", "Sensitivity", 50, 180, settings[5], "%");
            AddDropdown(settingsScroll, "帧率上限", "FrameRate", new[] { "30 FPS", "60 FPS", "120 FPS", "不限" }, settings[6]);
            AddDropdown(settingsScroll, "显示模式", "Display", new[] { "窗口", "无边框", "全屏" }, settings[7]);
            AddDropdown(settingsScroll, "分辨率", "Resolution", resolutions, settings[8]);
            AddDropdown(settingsScroll, "导入曲节拍", "BeatSource", new[] { "本地模型（推荐）", "传统分析" }, settings[9]);
            var tempo = Element("BpmRow", "row setting-row");
            settingsScroll.Add(tempo);
            tempo.Add(Text("曲目 BPM", "setting-name"));
            bpm = new IntegerField { name = "BpmOverride", isDelayed = true, tooltip = "0 为自动分析，支持 40–240 BPM" };
            bpm.AddToClassList("bpm-field");
            bpm.RegisterValueChangedCallback(evt => SettingChanged?.Invoke("Bpm", evt.newValue));
            tempo.Add(bpm);
            tempo.Add(Button("重新分析／应用", "RegenerateButton", "Regenerate", "secondary"));
            settingsScroll.Add(Text("0 为自动分析；手动 BPM 优先。更换分析方式后，可点「重新分析／应用」更新当前曲目。", "muted small wrap"));
            settingsScroll.Add(Text("暂停时调整补偿会从继续演奏起生效。", "muted small wrap"));
            var settingsActions = Element("SettingsActions", "row dialog-actions");
            settingsPanel.Add(settingsActions);
            settingsActions.Add(Button("制作人员", "Credits", "Credits", "quiet"));
            settingsActions.Add(Button("教程", "SettingsTutorial", "Tutorial", "quiet"));
            settingsActions.Add(Button("导出诊断", "Diagnostics", "Diagnostics", "quiet"));

            var deviceSelect = Panel("DeviceSelectPanel", "选择单人演奏设备", "small-dialog");
            deviceSelect.Add(Text("两台手机已连接。请选择本局使用的手机。", "muted wrap"));
            for (int i = 0; i < choosePhone.Length; i++)
            {
                choosePhone[i] = Button("", "ChoosePhone" + (i + 1), "ChoosePhone:" + (i + 1), "secondary phone-choice");
                deviceSelect.Add(choosePhone[i]);
            }

            var calibrationPanel = Panel("CalibrationPanel", "演奏前校准", "small-dialog");
            calibrationPanel.Add(Text("竖直握持手机，屏幕朝向自己，静止约 1.2 秒。", "muted wrap"));
            calibrationInfo = Text("", "calibration-info wrap");
            calibrationPanel.Add(calibrationInfo);
            var calibrationButtons = Element("CalibrationActions", "row dialog-actions");
            calibrationPanel.Add(calibrationButtons);
            calibrationButtons.Add(Button("打开连接", "CalibrationConnection", "Connection", "secondary"));
            calibrationButtons.Add(Button("取消", "CancelCalibration", "CancelCalibration", "quiet"));

            var habitPanel = Panel("HabitCalibrationPanel", "四向习惯校准（可选）", "small-dialog");
            habitDevice = Text("", "muted wrap", "HabitDevice");
            habitPanel.Add(habitDevice);
            habitPanel.Add(Text("竖直握持手机，屏幕朝向自己。按提示短促平移，不用甩腕；每次停稳再继续。", "muted wrap"));
            habitPrompt = Text("", "section-title wrap", "HabitPrompt");
            habitPanel.Add(habitPrompt);
            habitStatus = Text("", "muted wrap", "HabitStatus");
            habitPanel.Add(habitStatus);
            habitProgress = AddProgress(habitPanel, "HabitProgress", "progress calibration-progress");
            var habitActions = Element("HabitActions", "row dialog-actions");
            habitPanel.Add(habitActions);
            habitActions.Add(Button("取消", "HabitCancel", "HabitCancel", "quiet"));
            habitRetry = Button("重新训练", "HabitRetry", "HabitRetry", "secondary");
            habitActions.Add(habitRetry);
            habitDone = Button("应用个人配置", "HabitDone", "HabitDone", "primary");
            habitActions.Add(habitDone);

            var pausePanel = Panel("PausePanel", "演奏暂停", "small-dialog");
            pauseReason = Text("", "muted wrap");
            pausePanel.Add(pauseReason);
            resume = Button("继续演奏", "Continue", "Pause", "primary pause-action");
            restart = Button("重新开始", "Restart", "Restart", "secondary pause-action");
            reconnect = Button("连接设备", "PauseConnection", "Connection", "secondary pause-action");
            pausePanel.Add(resume);
            pausePanel.Add(reconnect);
            pausePanel.Add(Button("设置", "PauseSettings", "Settings", "secondary pause-action"));
            pausePanel.Add(restart);
            pausePanel.Add(Button("退出本局", "QuitRound", "Back", "quiet pause-action"));

            var shop = Panel("ShopPanel", "商店", "small-dialog");
            shopMessage = Text("", "muted wrap");
            shop.Add(shopMessage);
            var credits = Panel("CreditsPanel", "制作人员", "small-dialog");
            credits.Add(Text("PulseLink 项目组", "section-title"));
            credits.Add(Text("Unity 桌面游戏与 Android 体感控制器", "muted wrap"));

            var delete = Panel("DeletePanel", "移除导入的曲目", "small-dialog");
            deleteName = Text("", "muted wrap");
            delete.Add(deleteName);
            var deleteButtons = Element("DeleteButtons", "row dialog-actions");
            delete.Add(deleteButtons);
            deleteButtons.Add(Button("取消", "DeleteCancel", "CloseOverlay", "quiet"));
            deleteButtons.Add(Button("确认移除", "DeleteConfirm", "ConfirmDelete", "danger"));

            var countdown = Panel("CountdownPanel", "", "countdown-dialog");
            countdownLabel = Text("3", "countdown-number", "CountdownNumber");
            countdown.Add(countdownLabel);
            countdown.Add(Text("准备演奏", "muted"));
            panels = new[] { inputPanel, tutorial, connectionPanel, settingsPanel, deviceSelect, calibrationPanel, habitPanel, pausePanel, shop, credits, delete, countdown };
            foreach (VisualElement panel in panels) modal.Add(panel);
            UpdatePages();
        }

        public void Navigate(string destination)
        {
            page = destination == "Library" || destination == "SelectSong" ? "Library" : "Home";
            bool selecting = destination == "SelectSong";
            if (selectForRound != selecting || page == "Home")
            {
                filter = 0;
                search.SetValueWithoutNotify("");
                searchTerm = "";
                RefreshSongs();
            }
            selectForRound = selecting;
            UpdatePages();
        }

        public void SetOverlay(string name)
        {
            if (overlay == name) return;
            overlay = name;
            UpdatePages();
        }

        public void SetShopMessage(string message) => shopMessage.text = message;
        public void SetBpm(int value) => bpm.SetValueWithoutNotify(value);
        public VisualElement StageViewport(int index) => stages[index].Viewport;
        public void SetStageTexture(int index, RenderTexture texture) => stages[index].Image.image = texture;
        public void TickStageImpact(int index, PulseLinkGameFrame frame) => stages[index].ShowImpact(frame);
        public void ReleaseStageArt() => UnityEngine.Object.Destroy(stageEdgeGradient);

        static Texture2D CreateEdgeGradient()
        {
            const int side = 128;
            var texture = new Texture2D(side, side, TextureFormat.RGBA32, false, true)
                { name = "PulseLink Stage Edge Gradient", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var pixels = new Color32[side * side];
            for (int y = 0; y < side; y++)
                for (int x = 0; x < side; x++)
                {
                    float edge = Mathf.Min(Mathf.Min(x, side - 1 - x), Mathf.Min(y, side - 1 - y)) / (side - 1f);
                    byte alpha = (byte)Mathf.RoundToInt(255 * Mathf.Pow(1 - Mathf.SmoothStep(0, 1, edge / .095f), 1.35f));
                    pixels[y * side + x] = new Color32(255, 255, 255, alpha);
                }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        public void Render(PulseLinkUiState next)
        {
            state = next;
            UpdatePages();
            bool lobby = state.State == PlayState.Lobby;
            bool free = lobby && !state.Busy;
            Display(shell.Q<Button>("InputPanelClose"), !state.NeedsInput);
            single.SetEnabled(free && state.Ready && (state.KeyboardMode || state.ConnectedCount > 0));
            dual.SetEnabled(free && state.Ready && !state.KeyboardMode && state.ConnectedCount == 2);
            input.text = state.InputHint;
            devices.text = state.ConnectedCount + " / 2 台设备已连接";
            selectedInfo.text = state.SelectedSong >= 0 ? state.Songs[state.SelectedSong].Title : "曲库为空";
            setupInfo.text = state.ChartInfo;
            shell.Q<DropdownField>("BeatSource").SetEnabled(state.CanPrepareChart);
            bpm.SetEnabled(state.CanPrepareChart);
            shell.Q<Button>("RegenerateButton").SetEnabled(state.CanPrepareChart);
            libraryTitle.text = selectForRound ? "选曲与难度" : "曲库";
            selectionInfo.text = selectForRound ? state.Setup : "搜索、收藏和管理本地曲目";
            Display(begin, selectForRound);
            begin.SetEnabled(free && state.Ready);
            for (int i = 0; i < difficultyButtons.Length; i++)
            {
                difficultyButtons[i].EnableInClassList("active", state.Difficulty == i);
                difficultyButtons[i].SetEnabled(free && state.SelectedSong >= 0);
            }
            if (!ReferenceEquals(shownSongs, state.Songs) || shownSelection != state.SelectedSong)
            {
                shownSongs = state.Songs;
                shownSelection = state.SelectedSong;
                RefreshSongs();
            }
            songs.SetEnabled(free);
            shell.Q<Button>("RandomButton").SetEnabled(free && state.Songs.Length > 0);
            shell.Q<Button>("ImportButton").SetEnabled(free);
            shell.Q<Button>("RegenerateButton").SetEnabled(free && state.SelectedSong >= 0);
            bpm.SetEnabled(free);
            status.text = state.Notice;
            pauseReason.text = state.PauseReason;
            resume.SetEnabled(state.CanContinue);
            restart.SetEnabled(state.CanRestart);
            retry.SetEnabled(state.CanRestart);
            pause.SetEnabled(state.State == PlayState.Playing || state.State == PlayState.Countdown);
            Display(reconnect, !state.KeyboardMode);
            if (!ReferenceEquals(shownPairingEndpoints, state.PairingEndpoints))
            {
                shownPairingEndpoints = state.PairingEndpoints;
                pairingNetwork.choices = new List<string>(shownPairingEndpoints);
            }
            if (state.PairingIndex >= 0)
                pairingNetwork.SetValueWithoutNotify(state.PairingEndpoints[state.PairingIndex]);
            Display(pairingNetwork, state.PairingEndpoints.Length > 0);
            pairingNetwork.SetEnabled(state.PairingEndpoints.Length > 1);
            if (pairingQrImage.image != state.PairingTexture) pairingQrImage.image = state.PairingTexture;
            Display(pairingQrImage, state.PairingTexture != null);
            Display(pairingQrUnavailable, state.PairingTexture == null);
            copyPairingPin.SetEnabled(state.Pin.Length > 1);
            pairAddress.text = state.IP;
            pairPin.text = state.Pin;
            for (int i = 0; i < state.Devices.Length; i++)
            {
                PulseLinkDeviceView device = state.Devices[i];
                deviceState[i].text = !device.Connected ? "等待连接" : device.Calibrated ? "已校准" : "校准中";
                deviceState[i].EnableInClassList("online", device.Connected);
                deviceInfo[i].text = device.Telemetry;
                SetProgress(calibrationProgress[i], device.Progress);
                calibrate[i].SetEnabled(device.Connected);
                Display(habitTrain[i], device.CanTrainHabit);
                habitTrain[i].text = !device.HasHabitProfile ? "校准四向习惯（可选）" : device.UseHabitProfile ? "重做四向校准 · 个人" : "重做四向校准 · 默认";
                Display(habitMode[i], device.CanTrainHabit && device.HasHabitProfile);
                habitMode[i].text = device.UseHabitProfile ? "切换到默认识别" : "启用个人配置";
                choosePhone[i].text = "手机 " + (i + 1) + (device.Connected ? "  ·  " + device.Name : "  ·  未连接");
                choosePhone[i].SetEnabled(device.Connected);
            }
            Display(shell.Q<Button>("TutorialConnect"), !state.KeyboardMode && state.ConnectedCount == 0 && lobby);
            Display(tutorialDeviceList, !state.KeyboardMode && state.ConnectedCount > 0 && lobby);
            RenderHabit(state.Habit);
            tutorialInfo.text = state.KeyboardMode ? "音符从哪边来，就按哪个方向键；等它抵达同色判定垫再按。" :
                "连接并校准后，竖直握紧手机、屏幕朝自己。音符到达同色判定垫时，朝它来的方向短促平移手机，不用倾斜或转腕。每次挥完停稳再做下一个动作。";
            for (int i = 0; i < tutorialCards.Length; i++)
            {
                bool practiced = (state.TutorialMask & (1 << i)) != 0;
                tutorialCards[i].Q<Label>("Command").text = state.KeyboardMode ? Keys[i] : PhoneMoves[i];
                tutorialCards[i].Q<Label>("Practice").text = practiced ? "已练习" : "待练习";
                tutorialCards[i].EnableInClassList("practiced", practiced);
            }
            calibrationInfo.text = state.PauseReason;
            deleteName.text = "将「" + state.DeleteTitle + "」从曲库移除。原始音乐文件保留。";
            gameTitle.text = state.RoundTitle;
            gameMode.text = state.Players.Length == 2 ? "双人模式" : "单人模式";
            resultTitle.text = state.RoundTitle + " · 演奏完成";
            resultNotice.text = state.Notice;
            bool soloFinished = state.State == PlayState.Finished && state.Players.Length == 1;
            bool duelFinished = state.State == PlayState.Finished && state.Players.Length == 2;
            result.EnableInClassList("duel-result", duelFinished);
            Display(duelOutcome, duelFinished);
            if (soloFinished) soloResult.Present(state.Players[0]);
            else soloResult.Reset();
            if (duelFinished) duelResult.Present(state.Players[0], state.Players[1]);
            else duelResult.Reset();
            for (int i = 0; i < stages.Length; i++)
            {
                bool active = i < state.Players.Length;
                Display(stages[i].Root, active);
                Display(resultCards[i], active);
                if (!active) continue;
                PulseLinkPlayerView player = state.Players[i];
                stages[i].SetStats(player);
                resultPlayer[i].text = player.Title;
                resultDetails[i].SetStats(player);
            }
        }

        void RenderHabit(PulseLinkHabitView habit)
        {
            if (habit == null) return;
            habitDevice.text = habit.Device + " · 四个方向，各做两次；取消不会更改原配置。";
            string prompt = Symbols[(int)habit.Direction] + "  " + PhoneMoves[(int)habit.Direction];
            switch (habit.Step)
            {
                case MotionRecognizer.HabitStep.Baseline: prompt = "保持静止约 1.2 秒"; break;
                case MotionRecognizer.HabitStep.Settle: prompt = "请先停稳，等候动作提示"; break;
                case MotionRecognizer.HabitStep.Capturing: prompt = "动作已检测，请停稳"; break;
                case MotionRecognizer.HabitStep.Ready: prompt = "四向样本已通过检查"; break;
                case MotionRecognizer.HabitStep.Retry: prompt = "本次训练未完成"; break;
            }
            habitPrompt.text = prompt;
            switch (habit.Issue)
            {
                case MotionRecognizer.HabitIssue.Weak: habitStatus.text = "动作太轻或太短，请按提示再做一次。"; break;
                case MotionRecognizer.HabitIssue.RotationOrDepth: habitStatus.text = "检测到转腕、倾倒或前后推拉，请在屏幕平面内短促平移。"; break;
                case MotionRecognizer.HabitIssue.WrongDirection: habitStatus.text = "动作与提示方向不符，请看箭头再试。"; break;
                case MotionRecognizer.HabitIssue.Unsteady: habitStatus.text = "两次动作差异过大，或挥动后没有停稳。请重试当前动作。"; break;
                case MotionRecognizer.HabitIssue.SimilarDirections: habitStatus.text = "两个方向太相似。请重新训练，确保每个方向能明显区分。"; break;
                case MotionRecognizer.HabitIssue.Interrupted: habitStatus.text = habit.Step == MotionRecognizer.HabitStep.Retry
                    ? "连接已中断或变更。重新连接原手机后可重训，也可取消。" : "采样中断，请停稳后再做一次。"; break;
                default: habitStatus.text = habit.Step == MotionRecognizer.HabitStep.Ready ? "应用后，本次程序运行期间此手机可使用个人识别。下次演奏仍只需重测静止基线。" :
                    habit.Step == MotionRecognizer.HabitStep.Baseline ? "静止基线校准中…" : $"当前方向已接受 {habit.Accepted} / {MotionRecognizer.HabitTraining.Repetitions} 次"; break;
            }
            SetProgress(habitProgress, habit.Progress);
            Display(habitRetry, habit.Step == MotionRecognizer.HabitStep.Retry);
            habitRetry.SetEnabled(habit.CanRetry);
            Display(habitDone, habit.Step == MotionRecognizer.HabitStep.Ready);
            habitDone.SetEnabled(habit.CanApply);
        }

        public void TickGame(PulseLinkGameFrame[] frames, int count, double duration, int countdown)
        {
            if (count == 0) return;
            double timeLeft = Math.Max(0, duration - frames[0].SongTime);
            time.text = "剩余  " + TimeText(Math.Ceiling(timeLeft));
            SetProgress(progress, duration > 0 ? (float)(frames[0].SongTime / duration) : 0);
            for (int i = 0; i < count; i++) stages[i].ShowHit(frames[i]);
            countdownLabel.text = countdown.ToString();
        }

        void UpdatePages()
        {
            bool lobby = state.State == PlayState.Lobby;
            Display(header, lobby && header.childCount != 0);
            bool homeVisible = lobby && page == "Home";
            shell.EnableInClassList("home-full-bleed", homeVisible);
            Display(home, homeVisible);
            homeMotion.SetRunning(homeVisible);
            Display(library, lobby && page == "Library");
            Display(game, !lobby && state.State != PlayState.Finished);
            Display(result, state.State == PlayState.Finished);
            Display(status, lobby);
            Display(modal, !string.IsNullOrEmpty(overlay));
            bool countdown = overlay == "CountdownPanel";
            bool blocking = overlay.Length != 0 && !countdown;
            header.SetEnabled(!blocking);
            content.SetEnabled(!blocking);
            modal.pickingMode = countdown ? PickingMode.Ignore : PickingMode.Position;
            panels[panels.Length - 1].pickingMode = PickingMode.Ignore;
            modal.EnableInClassList("countdown-modal", countdown);
            foreach (VisualElement panel in panels) Display(panel, panel.name == overlay);
        }

        void RefreshSongs()
        {
            for (int i = 0; i < filters.Length; i++) filters[i].EnableInClassList("active", i == filter);
            songs.Clear();
            int count = 0;
            for (int i = 0; i < state.Songs.Length; i++)
            {
                PulseLinkSongView song = state.Songs[i];
                if (!DanceFilterMatches(song) || (filter == 1 && !song.Imported) || (filter == 2 && !song.Favorite) ||
                    song.Title.IndexOf(searchTerm, StringComparison.CurrentCultureIgnoreCase) < 0) continue;
                count++;
                int index = i;
                var row = Element("SongRow" + i, "row song-row");
                row.EnableInClassList("active", state.SelectedSong == index);
                songs.Add(row);
                var track = MakeButton("", "SelectSong" + i, () => SongSelected?.Invoke(index), "row track-button grow");
                row.Add(track);
                var cover = Artwork(song.Artwork);
                cover.AddToClassList("cover");
                track.Add(cover);
                var name = Text(song.Title + (string.IsNullOrEmpty(song.Genre) ? "" : "  ·  " + song.Genre + "  ·  " + song.SongDifficulty), "track-name grow");
                name.tooltip = song.Title;
                track.Add(name);
                track.Add(Text(TimeText(song.Duration), "duration-col muted"));
                var rowActions = Element("TrackActions" + i, "row action-col");
                row.Add(rowActions);
                string favoriteHint = song.Favorite ? "取消收藏" : "收藏";
                Button favorite = Button(song.Favorite ? "♥" : "♡", "Favorite" + i, "Favorite:" + i, "favorite");
                favorite.tooltip = favoriteHint;
                SetIcon(favorite, song.Favorite ? "FavoriteFull" : "FavoriteEmpty", favoriteHint);
                favorite.EnableInClassList("active", song.Favorite);
                rowActions.Add(favorite);
                if (song.Imported) rowActions.Add(Button("移除", "DeleteSong" + i, "Delete:" + i, "quiet remove"));
            }
            if (count == 0) songs.Add(Text(searchTerm.Length > 0 ? "没有匹配的曲目" : "此分类暂无曲目", "empty muted"));
        }

        VisualElement Panel(string name, string title, string variant = "")
        {
            var panel = Element(name, "dialog " + variant);
            if (!string.IsNullOrEmpty(title))
            {
                var heading = Element(name + "Heading", "row dialog-heading");
                panel.Add(heading);
                heading.Add(Text(title, "section-title grow pixel-cn"));
                string closeHint = name == "CreditsPanel" || name == "ConnectionPanel" || name == "SettingsPanel" ? "关闭／返回上一级" : "关闭";
                var close = Button("关闭", name + "Close", "CloseOverlay", "quiet dialog-close");
                SetIcon(close, "ModalClose", closeHint);
                heading.Add(close);
            }
            return panel;
        }

        Button Choice(string title, string detail, string name, string command)
        {
            var button = Button("", name, command, "secondary input-choice grow");
            button.Add(Text(title, "section-title"));
            button.Add(Text(detail, "muted small"));
            return button;
        }

        void AddSlider(VisualElement parent, string title, string id, int min, int max, int value, string suffix)
        {
            var row = Element(id + "Row", "row setting-row");
            parent.Add(row);
            row.Add(Text(title, "setting-name"));
            var slider = new SliderInt(min, max) { name = id, value = value };
            slider.AddToClassList("grow");
            row.Add(slider);
            var label = Text(value + suffix, "setting-value muted");
            row.Add(label);
            slider.RegisterValueChangedCallback(evt =>
            {
                label.text = evt.newValue + suffix;
                SettingChanged?.Invoke(id, evt.newValue);
            });
        }

        void AddDropdown(VisualElement parent, string title, string id, string[] choices, int index)
        {
            var row = Element(id + "Row", "row setting-row");
            parent.Add(row);
            row.Add(Text(title, "setting-name"));
            var dropdown = new DropdownField(new List<string>(choices), index) { name = id };
            dropdown.AddToClassList("grow");
            row.Add(dropdown);
            dropdown.RegisterValueChangedCallback(_ => SettingChanged?.Invoke(id, dropdown.index));
        }

        // UXML names are the contract between UI Builder and game actions.
        static T HomeElement<T>(VisualElement parent, string name) where T : VisualElement
        {
            return parent.Q<T>(name) ?? throw new InvalidOperationException(
                $"首页 PulseLinkHome.uxml 缺少名为 {name} 的 {typeof(T).Name}。请在 UI Builder 保留元素名称和类型。");
        }

        Button BindHomeButton(string name, string command, bool required = true)
        {
            Button button = required ? HomeElement<Button>(shell, name) : shell.Q<Button>(name);
            if (button != null) button.clicked += WithClickSound(() => ActionRequested?.Invoke(command));
            return button;
        }

        Button Button(string title, string name, string command, string classes)
        {
            return MakeButton(title, name, () => ActionRequested?.Invoke(command), classes);
        }

        Action WithClickSound(Action action) => () =>
        {
            ButtonClicked?.Invoke();
            action();
        };

        Button MakeButton(string title, string name, Action action, string classes)
        {
            var button = new Button(WithClickSound(action)) { text = title, name = name };
            AddClasses(button, classes);
            return button;
        }

        static void SetIcon(Button button, string asset, string label, string caption = null)
        {
            var texture = Resources.Load<Texture2D>("Feedback/Icons/" + asset);
            if (texture == null) return;
            button.tooltip = label;
            button.text = "";
            button.AddToClassList("art-icon-button");
            if (caption == null) button.AddToClassList("art-icon-only");
            var image = new Image { image = texture, name = button.name + "Icon", pickingMode = PickingMode.Ignore, scaleMode = ScaleMode.ScaleToFit };
            image.AddToClassList("art-button-image");
            button.Add(image);
            if (caption != null)
            {
                button.AddToClassList("art-icon-caption");
                button.Add(Text(caption, "art-button-caption"));
            }
        }

        static VisualElement Element(string name, string classes)
        {
            var element = new VisualElement { name = name };
            AddClasses(element, classes);
            return element;
        }

        static Label Text(string value, string classes, string name = "")
        {
            var label = new Label(value) { name = name, pickingMode = PickingMode.Ignore };
            AddClasses(label, classes);
            return label;
        }

        static Image Artwork(string name)
        {
            string path = string.IsNullOrEmpty(name) ? "pulselink-hero" : name;
            return new Image { image = Resources.Load<Texture2D>("Visuals/" + path), scaleMode = ScaleMode.ScaleAndCrop, pickingMode = PickingMode.Ignore };
        }

        static VisualElement AddProgress(VisualElement parent, string name, string classes)
        {
            VisualElement track = Element(name, classes);
            VisualElement fill = Element(name + "Fill", "progress-fill");
            track.Add(fill);
            parent.Add(track);
            return fill;
        }

        static void SetProgress(VisualElement fill, float value)
        {
            fill.style.width = Length.Percent(Mathf.Clamp01(value) * 100);
        }

        static void AddClasses(VisualElement element, string classes)
        {
            foreach (string name in classes.Split(' ')) if (name.Length > 0) element.AddToClassList(name);
        }

        static void Display(VisualElement element, bool value) => element.style.display = value ? DisplayStyle.Flex : DisplayStyle.None;
        static string TimeText(double seconds) => TimeSpan.FromSeconds(Math.Max(0, seconds)).ToString(@"m\:ss");

        sealed class ResultMetrics
        {
            static readonly string[] Grades = { "Perfect", "Great", "Good", "Miss" };
            readonly Label maxCombo, accuracy;
            readonly Label[] counts = new Label[4];
            public readonly VisualElement Root;

            public ResultMetrics(int player)
            {
                Root = Element("ResultMetrics" + player, "result-metrics");
                Root.pickingMode = PickingMode.Ignore;
                var summary = Element("ResultSummary" + player, "row result-metric-row");
                maxCombo = AddMetric(summary, "最高连击", "MaxCombo" + player, "", false);
                accuracy = AddMetric(summary, "准确率", "Accuracy" + player, "", false);
                Root.Add(summary);
                var markers = Element("ResultGrades" + player, "row result-metric-row result-grade-row");
                for (int i = 0; i < Grades.Length; i++)
                    counts[i] = AddMetric(markers, Grades[i], "Grade" + player + "-" + i, "result-grade-" + i, true);
                Root.Add(markers);
            }

            static Label AddMetric(VisualElement row, string caption, string id, string variant, bool english)
            {
                var metric = Element(id, "result-metric grow " + variant);
                row.Add(metric);
                metric.Add(Text(caption, "result-metric-caption " + (english ? "pixel-en" : ""), id + "Caption"));
                var value = Text("0", "result-metric-number pixel-en", id + "Value");
                metric.Add(value);
                return value;
            }

            public void SetStats(PulseLinkPlayerView player)
            {
                maxCombo.text = player.MaxCombo.ToString("N0");
                accuracy.text = $"{player.Accuracy:F1}%";
                for (int i = 0; i < counts.Length; i++) counts[i].text = player.Counts[i].ToString("N0");
            }
        }

        sealed class StagePanel
        {
            public readonly VisualElement Root, Viewport;
            public readonly Image Image;
            readonly Label title, score, combo, hit, milestone;
            readonly Image edge;
            PulseLinkNoteView[] notes;
            double edgeStart = -100, milestoneStart = -100, lastMissFlash = -100;
            float edgeStrength, edgeDuration;
            bool redEdge;

            public StagePanel(int index, Texture2D gradient)
            {
                Root = Element("PlayerStage" + index, "stage grow stage-" + index);
                var hud = Element("PlayerHud" + index, "row player-hud");
                Root.Add(hud);
                title = Text("", "player-name grow");
                hud.Add(title);
                score = Text("0", "score", "Score" + index);
                combo = Text("0 连击", "combo", "Combo" + index);
                hud.Add(score);
                hud.Add(combo);
                Viewport = Element("StageViewport" + index, "viewport grow");
                Root.Add(Viewport);
                Image = new Image { name = "StageImage" + index, scaleMode = ScaleMode.StretchToFill, pickingMode = PickingMode.Ignore };
                Image.AddToClassList("stage-image");
                Viewport.Add(Image);
                edge = new Image { name = "ImpactEdge" + index, image = gradient,
                    scaleMode = ScaleMode.StretchToFill, pickingMode = PickingMode.Ignore };
                edge.AddToClassList("stage-image");
                Display(edge, false);
                Viewport.Add(edge);
                hit = Text("", "hit", "Hit" + index);
                hit.pickingMode = PickingMode.Ignore;
                Viewport.Add(hit);
                milestone = Text("", "combo-milestone", "ImpactCombo" + index);
                milestone.pickingMode = PickingMode.Ignore;
                Display(milestone, false);
                Viewport.Add(milestone);
                var legend = Element("StageLegend" + index, "row legend");
                Root.Add(legend);
                for (int i = 0; i < Actions.Length; i++)
                    legend.Add(Text(Symbols[i] + "  " + Actions[i], "legend-item lane-" + i));
            }

            public void SetStats(PulseLinkPlayerView player)
            {
                title.text = player.Title;
                score.text = player.Score.ToString("N0");
                combo.text = player.Combo + " 连击";
            }

            public void ShowImpact(PulseLinkGameFrame frame)
            {
                double time = frame.SongTime;
                if (!ReferenceEquals(notes, frame.Notes))
                {
                    notes = frame.Notes;
                    edgeStart = milestoneStart = lastMissFlash = -100;
                }
                foreach (PulseLinkImpact impact in frame.Impacts)
                {
                    if (impact.Grade == Grade.Miss)
                    {
                        if (time - lastMissFlash >= .32)
                        {
                            StartEdge(time, impact.BrokeCombo ? .62f : .43f, .25f, true);
                            lastMissFlash = time;
                        }
                    }
                    else if (impact.IsMilestone || impact.Grade == Grade.Perfect || impact.Grade == Grade.Great)
                    {
                        float strength = impact.IsMilestone ? .76f : impact.Grade == Grade.Perfect ? .61f : .30f;
                        StartEdge(time, strength, impact.IsMilestone ? .32f : .23f, false);
                    }
                    if (impact.IsMilestone)
                    {
                        milestone.text = $"{impact.Combo} COMBO";
                        milestoneStart = time;
                    }
                }
                float opacity = EdgeOpacity(time);
                Display(edge, opacity > 0);
                edge.style.opacity = opacity;
                float age = (float)(time - milestoneStart);
                const float life = .69f;
                Display(milestone, age >= 0 && age < life);
                if (age < 0 || age >= life) return;
                Vector3 uv = frame.ComboAnchorViewport;
                float width = Viewport.layout.width, height = Viewport.layout.height;
                if (!(width > 0) || !(height > 0)) return;
                float labelWidth = Mathf.Min(188, width);
                milestone.style.width = labelWidth;
                milestone.style.left = Mathf.Clamp(uv.x * width - labelWidth / 2, 0, width - labelWidth);
                milestone.style.top = Mathf.Clamp((1 - uv.y) * height - 42 - (31 * age / life), 0, Mathf.Max(0, height - 40));
                milestone.style.opacity = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.27f, life, age));
                float pop = 1 + .19f * Mathf.Sin(Mathf.Clamp01(age / .20f) * Mathf.PI);
                milestone.style.scale = new Scale(new Vector3(pop, pop, 1));
            }

            float EdgeOpacity(double time)
            {
                float age = (float)(time - edgeStart);
                if (age < 0 || age >= edgeDuration) return 0;
                float remaining = 1 - age / edgeDuration;
                return edgeStrength * remaining * remaining;
            }

            void StartEdge(double time, float strength, float duration, bool miss)
            {
                // Same-colour pulses never add; retain the brighter tail if the next hit is weaker.
                if (miss == redEdge) strength = Mathf.Max(strength, EdgeOpacity(time));
                redEdge = miss;
                edgeStart = time;
                edgeDuration = duration;
                edgeStrength = strength;
                edge.tintColor = miss ? new Color(1f, .18f, .26f) : new Color(.23f, 1f, .55f);
            }

            public void ShowHit(PulseLinkGameFrame frame)
            {
                hit.text = frame.Flash > 0 ? frame.LastHit : "";
                hit.style.opacity = (float)frame.Flash;
                hit.EnableInClassList("hit-miss", frame.LastHit == "MISS");
                hit.EnableInClassList("hit-good", frame.LastHit == "GOOD");
            }
        }
    }
}
