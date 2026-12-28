using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PulseLink.Core;
using PulseLink.UnityUI;
using UnityEngine;
using UnityEngine.UIElements;

namespace PulseLink.UnityRuntime
{
    /// <summary>Opt-in real Unity Player verification through the shipped UI and local UDP input.</summary>
    public sealed class PlayerVerification : MonoBehaviour
    {
        static readonly MethodInfo InvokeClick = typeof(Clickable).GetMethod("Invoke",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(EventBase) }, null);
        readonly PlayerReport report = new PlayerReport();
        PulseLinkApplication app;
        string output;
        LocalController first, second;

        IEnumerator Start()
        {
            output = Path.GetFullPath(StoragePaths.Argument("--verification-output") ?? Path.Combine(StoragePaths.DataRoot, "Verification"));
            Directory.CreateDirectory(output);
            app = GetComponent<PulseLinkApplication>();
            yield return WaitFor(() => app.Ready || !string.IsNullOrEmpty(app.Error), 45);
            Check("Startup imports real chart and local font", app.Ready && app.Server != null && Resources.Load<Font>("Fonts/NotoSansSC") != null, app.Error);
            if (!app.Ready || app.Server == null) { Finish(); yield break; }
            while (!UnityEngine.Rendering.SplashScreen.isFinished) yield return null;
            Screen.SetResolution(1500, 900, FullScreenMode.Windowed);
            yield return new WaitForSecondsRealtime(.45f);
            Check("Startup asks for keyboard or phone", Visible("InputPanel") && !Button("SingleMode").enabledSelf, "Startup modal and zero phones");
            yield return Capture("unity-input.png");
            yield return Click("PhoneInput");
            Check("Phone tutorial shows four actions", Visible("TutorialPanel") && Visible("TutorialAction3"), "Phone input flow");
            yield return Click("TutorialConnect");
            Check("Phone tutorial can open connection and return", Visible("ConnectionPanel"), "Optional phone practice setup");
            yield return Click("ConnectionPanelClose");
            Check("Connection returns to the tutorial", Visible("TutorialPanel"), "Tutorial remains open");
            yield return Click("TutorialSkip");
            Check("Phone mode opens pairing instructions", Visible("ConnectionPanel"), "No phones paired");
            var pairingImage = app.Root.Q<Image>("PairingQrImage");
            var network = app.Root.Q<DropdownField>("PairingNetwork");
            Check("QR round trips the v1 fixture and preserves leading-zero PIN", Visible("PairingQrImage") &&
                DecodePairingQr(pairingImage.image as Texture2D) == "pulselink://pair?v=1&ip=192.168.1.20&port=19740&pin=038271" &&
                app.Root.Q<Label>("PairingPin").text.Replace(" ", "") == "038271", "Screen texture is decodable and matches manual fields");
            network.index = 1;
            yield return null;
            Check("Switching the adapter updates both QR and manual endpoint", DecodePairingQr(pairingImage.image as Texture2D) ==
                "pulselink://pair?v=1&ip=10.0.0.8&port=19740&pin=038271" && app.Root.Q<Label>("PairingIP").text.Contains("10.0.0.8"),
                "One IPv4 per QR, existing UDP workflow unchanged");
            Check("QR excludes unsupported ports, loopback and malformed PINs", PairingQr.Payload(IPAddress.Parse("192.168.1.20"), 19741, "038271") == null &&
                PairingQr.Payload(IPAddress.Loopback, 19740, "038271") == null && PairingQr.Payload(IPAddress.Parse("192.168.1.20"), 19740, "38271") == null,
                "No invalid endpoint advertised");
            network.index = 0;
            yield return Capture("unity-connect-empty.png");
            yield return Click("ConnectionPanelClose");
            Check("No phones disables both phone modes", !Button("SingleMode").enabledSelf && !Button("DualMode").enabledSelf, "Mode gating");

            yield return Click("InputMode");
            yield return Click("KeyboardInput");
            Check("Keyboard tutorial shows four actions", Visible("TutorialPanel") && Visible("TutorialAction0"), "Keyboard input flow");
            yield return Capture("unity-tutorial.png");
            yield return Click("TutorialDone");
            Check("Keyboard bypasses phone requirement", Button("SingleMode").enabledSelf && !Button("DualMode").enabledSelf, "Keyboard solo");
            var homeMotion = app.Root.Q("HomeMotionLayer");
            var firstNote = homeMotion?.Q(className: "home-flying-note");
            var noteBefore = firstNote?.style.translate.value;
            yield return new WaitForSecondsRealtime(.15f);
            Check("Editable home has moving, non-pickable artwork and no song strip", Visible("HomePage") &&
                homeMotion != null && homeMotion.childCount >= 41 && homeMotion.Children().All(child => child.pickingMode == PickingMode.Ignore) &&
                firstNote != null && !firstNote.style.translate.value.Equals(noteBefore.Value) &&
                app.Root.Q("HomeBar") == null && app.Root.Q("ConnectedCount").parent.name == "HomeToolbar",
                "Home background motion and top connection status");
            var heroTitle = app.Root.Q<Label>("HeroTitle");
            Check("PulseLink title uses embedded Pixelify and Chinese uses embedded Fusion Pixel", heroTitle.text == "PulseLink" &&
                UsesPixelFont(heroTitle, "PixelifyUI") && UsesPixelFont(Button("SingleMode"), "FusionPixelUI") &&
                UsesPixelFont(app.Root.Q("PulseLinkRoot"), "FusionPixelUI"),
                "Pixelify for branding; Fusion Pixel is the game-wide default");
            Check("Home gear, power and shopping cart preserve button bindings; currency icon is larger", Button("NavSettings").Q<Image>()?.image != null &&
                Button("ExitGame").Q<Image>()?.image != null && Button("Shop").Q<Image>()?.image == Resources.Load<Texture2D>("Feedback/Icons/ShopCart") &&
                app.Root.Q<Image>("CurrencyIcon")?.resolvedStyle.width > 30, "Texture assets and resolved size");
            Check("Kenney feedback assets import as audio clips", Enumerable.Range(1, 5).All(i => Resources.Load<AudioClip>($"Feedback/Audio/click_{i:000}") != null) &&
                Resources.Load<AudioClip>("Feedback/Audio/hit")?.length > 0 && Resources.Load<AudioClip>("Feedback/Audio/count")?.length > 0,
                "Five click variants, hit and count");
            Check("Trophies use inclusive 30, 50 and 70 percent thresholds", SoloResultFeedback.GetTrophyTier(29.99) == SoloResultFeedback.TrophyTier.None &&
                SoloResultFeedback.GetTrophyTier(30) == SoloResultFeedback.TrophyTier.Bronze &&
                SoloResultFeedback.GetTrophyTier(49.99) == SoloResultFeedback.TrophyTier.Bronze &&
                SoloResultFeedback.GetTrophyTier(50) == SoloResultFeedback.TrophyTier.Silver &&
                SoloResultFeedback.GetTrophyTier(69.99) == SoloResultFeedback.TrophyTier.Silver &&
                SoloResultFeedback.GetTrophyTier(70) == SoloResultFeedback.TrophyTier.Gold, "Exact trophy boundaries");
            Check("Celebration has both families of Kenney audio clips", new[] { "confirmation_001", "confirmation_002", "confirmation_003", "confirmation_004", "glass_002", "glass_003", "pluck_001", "pluck_002" }
                .All(name => Resources.Load<AudioClip>("Feedback/Audio/" + name)?.length > 0), "Both layers have randomized clip choices");
            int buttonClicks = 0;
            app.View.ButtonClicked += () => buttonClicks++;
            CheckHomeHitTargets("1500×900");
            yield return Capture("unity-home.png");
            yield return Click("Shop");
            Check("Home shop button still opens its panel", Visible("ShopPanel"), "UXML click binding");
            Check("A UI button requests exactly one click sound", buttonClicks == 1, "One event despite UI navigation");
            var close = Button("ShopPanelClose");
            Check("Shared dialog close uses the supplied red X with a usable target", close.Q<Image>()?.image ==
                Resources.Load<Texture2D>("Feedback/Icons/ModalClose") && IsBareIcon(close) && close.worldBound.width >= 42 &&
                close.worldBound.height >= 42 && close.focusable && close.tooltip == "关闭" &&
                app.Root.Q("CountdownPanelClose") == null, "Dialog close only; titleless countdown remains buttonless");
            yield return Click("ShopPanelClose");
            yield return Click("NavConnection");
            Check("Home connection button still opens pairing", Visible("ConnectionPanel"), "UXML click binding");
            yield return Click("ConnectionPanelClose");

            yield return Click("NavLibrary");
            Check("Local library opens", Visible("LibraryPage"), "UI Toolkit navigation");
            Check("Library retains normal page margins", !app.Root.Q("PulseLinkRoot").ClassListContains("home-full-bleed") &&
                app.Root.Q("LibraryPage").worldBound.xMin > app.Root.worldBound.xMin + 10, "No bleed into other screens");
            Check("Library back button has no fill or border", IsBareIcon(Button("LibraryBack")), "Only the image is drawn at rest");
            if (UserSettings.Load().favorites.Contains(app.Library.Songs[0].id)) yield return Click("Favorite0");
            var emptyHeart = Button("Favorite0").Q<Image>();
            Rect emptyHeartBounds = emptyHeart.worldBound;
            bool wasEmpty = emptyHeart.image == Resources.Load<Texture2D>("Feedback/Icons/FavoriteEmpty") && Button("Favorite0").tooltip == "收藏";
            yield return Click("Favorite0");
            var fullHeart = Button("Favorite0").Q<Image>();
            Check("Favorite switches between aligned empty and full pixel hearts", wasEmpty &&
                fullHeart.image == Resources.Load<Texture2D>("Feedback/Icons/FavoriteFull") && Button("Favorite0").tooltip == "取消收藏" &&
                SameBounds(fullHeart.worldBound, emptyHeartBounds), "Two recognizable silhouettes in one hit target");
            yield return Click("Filter2");
            Check("Favorite filter includes only the saved track", Visible("SongRow0") && !Visible("SongRow1") &&
                UserSettings.Load().favorites.Contains(app.Library.Songs[0].id), "Saved local preference");
            app.Root.Q<TextField>("SongSearch").value = "不存在的曲目";
            Check("Search filters the visible list", !Visible("SongRow0"), "Real TextField change");
            app.Root.Q<TextField>("SongSearch").value = "";
            yield return Click("Filter0");
            Check("Library title, song names and search all use pixel fonts", UsesPixelFont(app.Root.Q("ChartInfo"), "FusionPixelUI") &&
                UsesPixelFont(app.Root.Q("SongRow0").Q(className: "track-name"), "FusionPixelUI") &&
                UsesPixelFont(app.Root.Q<TextField>("SongSearch").Q(className: "unity-text-field__input"), "FusionPixelUI") &&
                UsesPixelFont(Button("ImportButton"), "FusionPixelUI"), "Includes runtime song names and the internal input text element");
            yield return Capture("unity-library.png");
            yield return Click("LibraryBack");
            yield return Click("NavSettings");
            Check("Settings expose volume, vibration, timing and display", Visible("SettingsPanel") &&
                app.Root.Q<SliderInt>("GameVolume") != null && app.Root.Q<DropdownField>("Resolution") != null &&
                app.Root.Q<SliderInt>("Vibration") != null && app.Root.Q<SliderInt>("Offset") != null, "Actual UI Toolkit settings");
            app.Root.Q<DropdownField>("FrameRate").index = 2;
            Check("Frame limit applies", Application.targetFrameRate == 120, "Unity runtime target");
            app.Root.Q<DropdownField>("FrameRate").index = 1;
            yield return Capture("unity-settings.png");
            yield return Click("SettingsPanelClose");

            Task prepare = app.PrepareVerificationSongAsync(8);
            yield return WaitFor(() => prepare.IsCompleted, 30);
            Check("Prepare a short real audio chart", prepare.IsCompletedSuccessfully && app.CurrentChart.Notes.Count > 4, prepare.Exception?.ToString() ?? "");
            if (!prepare.IsCompletedSuccessfully) { Finish(); yield break; }
            yield return Click("SingleMode");
            Check("Single mode opens song and difficulty selection", Visible("LibraryPage") && Visible("StartButton") && Visible("Difficulty2"), "Mode to song selection");
            yield return Capture("unity-select.png");
            yield return Click("StartButton");
            Check("Keyboard starts countdown directly", app.State == PlayState.Countdown && !Visible("CalibrationPanel"), "No phone calibration for keyboard");
            yield return WaitFor(() => app.State == PlayState.Playing && app.AudioOutput.timeSamples > .15 * app.AudioOutput.clip.frequency, 5);
            Check("Audio sample clock advances in Player", app.State == PlayState.Playing && app.AudioOutput.isPlaying, "Real Unity audio source");
            RhythmStage3D stage = app.Stage(0);
            StageScenery scenery = stage.GetComponentInChildren<StageScenery>(true);
            Check("Editable stage prefab supplies floor, independent rails, pads and judgment rings", HasStageScenery(scenery),
                "The actual game loads the persistent prefab with valid mesh and material references");
            yield return WaitFor(() => stage.VisibleNoteCount > 0, 1);
            Check("Perspective 3D tiles are rendered", stage.Output != null && stage.IsVisible && !stage.StageCamera.orthographic &&
                RhythmStage3D.TileThickness > .2f && stage.VisibleNoteCount > 0 && RenderTextureHasColor(stage.Output), "Camera and real pixel readback");
            int tracked = 0;
            Vector3 before, after = Vector3.zero;
            bool wasVisible = stage.TryGetNotePosition(tracked, out before);
            yield return new WaitForSecondsRealtime(.12f);
            Check("Notes move inward on the real song clock", wasVisible && stage.TryGetNotePosition(tracked, out after) &&
                after.magnitude < before.magnitude - .12f, "Radial distance decreases");
            yield return WaitFor(() => app.AudioOutput.time >= 1.6f, 3);
            yield return Capture("unity-single.png");
            Check("In-game pause icon has no fill or border", IsBareIcon(Button("PauseButton")), "Icon hit target is still the same Button");
            yield return Click("PauseButton");
            int pausedSamples = app.AudioOutput.timeSamples;
            Vector3 pausedPosition = Vector3.zero;
            tracked = Enumerable.Range(0, app.CurrentChart.Notes.Count).FirstOrDefault(index => stage.TryGetNotePosition(index, out _));
            wasVisible = stage.TryGetNotePosition(tracked, out pausedPosition);
            yield return new WaitForSecondsRealtime(.20f);
            Check("Pause freezes audio and notes", app.State == PlayState.Paused && app.AudioOutput.timeSamples == pausedSamples &&
                wasVisible && stage.TryGetNotePosition(tracked, out after) && Vector3.Distance(pausedPosition, after) < .001f, "Sample and mesh position readback");
            yield return Capture("unity-pause.png");
            yield return Click("PauseSettings");
            Check("Settings available from pause", Visible("SettingsPanel") && app.State == PlayState.Paused, "Round retained");
            yield return Click("SettingsPanelClose");
            Check("Closing settings returns to pause", Visible("PausePanel"), "Modal navigation");
            yield return Click("Continue");
            yield return WaitFor(() => app.State == PlayState.Playing, 5);
            foreach (Note note in app.CurrentChart.Notes)
            {
                yield return WaitFor(() => app.State != PlayState.Playing || app.AudioOutput.time >= note.Time, 3);
                app.VerificationKeyboardGesture(note.Gesture, app.AudioOutput.time);
            }
            var resultTicks = new List<double>();
            int reveals = 0;
            var resultTier = SoloResultFeedback.TrophyTier.None;
            app.View.ResultTick += () => resultTicks.Add(Time.realtimeSinceStartupAsDouble);
            app.View.ResultFinished += tier => { reveals++; resultTier = tier; };
            yield return WaitFor(() => app.State == PlayState.Finished, 4);
            Check("Single round settles with a real score", app.State == PlayState.Finished && app.JudgeFor(0).Score > 0 &&
                app.JudgeFor(0).Resolved == app.CurrentChart.Notes.Count && !stage.IsVisible, "Actual game loop");
            Check("Solo presentation starts at zero and hides the trophy", app.Root.Q<Label>("SoloResultScore").text == "0" &&
                !Visible("SoloResultAward"), "Presentation does not replace actual game score");
            var icon = app.Root.Q<Image>("SoloResultTrophyIcon");
            foreach (var item in new[] { ("Bronze", "30"), ("Silver", "50"), ("Gold", "70") })
            {
                Texture2D expected = Resources.Load<Texture2D>("Feedback/Icons/Trophy" + item.Item1);
                yield return WaitFor(() => icon.image == expected || reveals != 0, 2);
                Check(item.Item1 + " trophy appears at the " + item.Item2 + "% marker", expected != null && icon.image == expected &&
                    app.Root.Q("SoloMark" + item.Item2).ClassListContains("solo-mark-lit") && reveals == 0,
                    "Threshold pop-up shown during the count, before final celebration");
            }
            yield return WaitFor(() => reveals == 1, 3);
            var soloFill = app.Root.Q("SoloResultProgressFill");
            Check("Solo score counts to real score, then reveals its trophy", reveals == 1 && Visible("SoloResultAward") &&
                app.Root.Q<Label>("SoloResultScore").text == app.JudgeFor(0).Score.ToString("N0") &&
                Mathf.Abs(soloFill.style.width.value.value - (float)app.JudgeFor(0).Accuracy) < .01f &&
                app.Root.Q<Image>("SoloResultTrophyIcon")?.image != null, "Score, percent and art are rendered");
            Check("Counting starts faster, accelerates and takes longer", resultTicks.Count >= 18 &&
                resultTicks[resultTicks.Count - 1] - resultTicks[resultTicks.Count - 3] < resultTicks[2] - resultTicks[0] &&
                resultTicks[resultTicks.Count - 1] - resultTicks[0] > 2.4, "Uses realtime cadence");
            yield return new WaitForSecondsRealtime(.23f);
            var paper = app.Root.Q("SoloResultConfetti");
            Check("Highest trophy enlarges and launches one non-pickable confetti burst", reveals == 1 && resultTier == SoloResultFeedback.TrophyTier.Gold &&
                icon.style.scale.value.value.x > 1.12f && paper.childCount >= 30 && paper.Children().All(e => e.pickingMode == PickingMode.Ignore), "Final award only");
            Check("Back arrow with caption is to the left of Retry", Button("ResultHome").Q<Label>()?.text == "返回" &&
                Button("ResultHome").worldBound.xMax <= Button("Retry").worldBound.xMin, "Result navigation");
            yield return Capture("unity-single-result.png");
            yield return Click("Retry");
            Check("Replay resets the round", app.State == PlayState.Countdown && app.JudgeFor(0).Score == 0 &&
                paper.childCount == 0 && !Visible("SoloResultFeedback"), "Same chart with fresh score, celebration cleared");
            yield return Click("PauseButton");
            yield return Click("QuitRound");

            yield return Click("InputMode");
            yield return Click("PhoneInput");
            yield return Click("TutorialDone");
            first = new LocalController(app.Server, 1);
            yield return WaitFor(() => first.Paired, 3);
            yield return new WaitForSecondsRealtime(.25f);
            Check("One phone enables only single-player", Button("SingleMode").enabledSelf && !Button("DualMode").enabledSelf, "Real UDP pairing");
            second = new LocalController(app.Server, 2);
            yield return WaitFor(() => second.Paired, 3);
            yield return new WaitForSecondsRealtime(.25f);
            Check("Two phones enable both modes", Button("SingleMode").enabledSelf && Button("DualMode").enabledSelf, "Two UDP endpoints");
            yield return Capture("unity-connected.png");
            yield return Click("ConnectionPanelClose");
            yield return Click("TutorialButton");
            yield return new WaitForSecondsRealtime(1.3f); // Let the paired fixture calibrate before practicing.
            foreach (Gesture direction in new[] { Gesture.SwipeDown, Gesture.SwipeRight, Gesture.SwipeLeft, Gesture.SwipeUp })
            {
                first.Swipe(direction);
                yield return WaitFor(() => app.Root.Q("TutorialAction" + (int)direction).ClassListContains("practiced"), 1);
                yield return new WaitForSecondsRealtime(.32f);
            }
            Check("Four directional UDP swipes light up the matching tutorial cards", Enumerable.Range(0, 4).All(index =>
                app.Root.Q("TutorialAction" + index).ClassListContains("practiced")), "Existing controller datagrams, calibrated direction recognition");
            yield return Click("TutorialDone");
            yield return Click("SingleMode");
            Check("Single-player with two devices prompts for a device", Visible("DeviceSelectPanel") &&
                Button("ChoosePhone1").enabledSelf && Button("ChoosePhone2").enabledSelf, "Explicit device choice");
            yield return Click("ChoosePhone2");
            Check("Second device can be selected for a solo round", Visible("StartButton") && app.Root.Q("LibraryHeading").worldBound.width > 100, "Select song");
            yield return Click("LibraryBack");
            yield return Click("DualMode");
            yield return Click("StartButton");
            Check("Phone rounds enter pre-play calibration", Visible("CalibrationPanel"), "Both devices use independent baselines");
            yield return WaitFor(() => app.State == PlayState.Playing, 7);
            Check("Both calibrated phones start a shared clock", app.State == PlayState.Playing && app.Stage(1) != null, "Split-screen round");
            if (app.State != PlayState.Playing) { Finish(); yield break; }
            yield return WaitFor(() => app.Stage(1)?.Output != null && app.AudioOutput.time >= 1.6f, 3);
            Rect a = app.Root.Q("StageViewport0").worldBound;
            Rect b = app.Root.Q("StageViewport1").worldBound;
            Check("Split stages have independent perspective cameras and visible output",
                a.width > 250 && b.width > 250 && a.xMax <= b.xMin + 1 && stage.Output != app.Stage(1).Output &&
                RenderTextureHasColor(app.Stage(1).Output), "Actual layout and independent RenderTextures");
            var secondScenery = app.Stage(1)?.GetComponentInChildren<StageScenery>(true);
            Check("Double-player stages use separate instances of the same editable scenery", HasStageScenery(scenery) &&
                HasStageScenery(secondScenery) && scenery != secondScenery &&
                scenery.Pad(0).GetComponent<MeshFilter>().sharedMesh == secondScenery.Pad(0).GetComponent<MeshFilter>().sharedMesh &&
                Vector3.Distance(scenery.transform.position, secondScenery.transform.position) > stage.StageCamera.farClipPlane,
                "Independent stage transforms and shared assets");
            yield return Capture("unity-dual.png");

            Note swing = app.CurrentChart.Notes.First(note => note.Gesture == Gesture.SwipeDown);
            yield return WaitFor(() => app.AudioOutput.time >= swing.Time - .02, 5);
            first.Swipe(swing.Gesture);
            yield return WaitFor(() => app.JudgeFor(0).Score > 0, 1);
            Check("Only the phone that hits receives a score", app.JudgeFor(0).Score > 0 && app.JudgeFor(1).Score == 0, "Sensor frame to selected Judge");
            Check("Double-player hits have local flashes and departures", EdgeIsGreen(0) && !EdgeIsGreen(1) &&
                stage.TryGetDeparture(app.CurrentChart.Notes.IndexOf(swing), out _, out _, out _) &&
                !app.Stage(1).TryGetDeparture(app.CurrentChart.Notes.IndexOf(swing), out _, out _, out _), "The hit does not enter the other player's stage or edge layer");
            yield return Capture("unity-dual-hit.png");
            second.Dispose();
            second = null;
            yield return WaitFor(() => app.State == PlayState.Paused, 3);
            Check("Second device leaving pauses both players", app.State == PlayState.Paused && !Button("Continue").enabledSelf &&
                app.JudgeFor(0).Score > 0, "Shared clock and retained score");
            yield return Capture("unity-disconnect.png");
            int remainingSamples = app.AudioOutput.timeSamples;
            second = new LocalController(app.Server, 2);
            yield return WaitFor(() => second.Paired && Button("Continue").enabledSelf, 5);
            Check("Original phone reconnects and recalibrates", second.Paired && Button("Continue").enabledSelf && app.State == PlayState.Paused, "New endpoint, same device");
            yield return Click("Continue");
            Check("Reconnect countdown retains song position and score", app.State == PlayState.Countdown &&
                app.AudioOutput.timeSamples == remainingSamples && app.JudgeFor(0).Score > 0, "Frozen shared clock and first score");
            yield return WaitFor(() => app.State == PlayState.Playing, 5);
            Note nextSwing = app.CurrentChart.Notes.First(note => note.Gesture == Gesture.SwipeDown && note.Time > app.AudioOutput.time + .15);
            int firstScore = app.JudgeFor(0).Score;
            yield return WaitFor(() => app.AudioOutput.time >= nextSwing.Time - .02, 4);
            second.Swipe(nextSwing.Gesture);
            yield return WaitFor(() => app.JudgeFor(1).Score > 0, 1);
            Check("Reconnected second phone can score independently", app.JudgeFor(1).Score > 0 &&
                app.JudgeFor(0).Score == firstScore, "Second sensor frame uses second Judge");
            // Finish the remaining real chart with deterministic timing after validating both real UDP paths.
            foreach (Note note in app.CurrentChart.Notes.Where(n => n.Time > app.AudioOutput.time + .20).ToArray())
            {
                yield return WaitFor(() => app.State != PlayState.Playing || app.AudioOutput.time >= note.Time, 2);
                app.VerificationRoundGesture(0, note.Gesture, note.Time - .085);
                app.VerificationRoundGesture(1, note.Gesture, note.Time);
            }
            yield return WaitFor(() => app.State == PlayState.Finished, 14);
            string[] saved = File.ReadAllLines(Path.Combine(StoragePaths.DataRoot, "results.jsonl"));
            if (saved.Length < 3) { Check("Saved dual records", false, saved.Length + " record(s)"); Finish(); yield break; }
            SavedResult p1 = JsonUtility.FromJson<SavedResult>(saved[saved.Length - 2]);
            SavedResult p2 = JsonUtility.FromJson<SavedResult>(saved[saved.Length - 1]);
            Check("Dual settlement saves both distinct scores", app.State == PlayState.Finished && Visible("ResultPlayer1") &&
                p1.roundId == p2.roundId && p1.playerSlot == 1 && p2.playerSlot == 2 && p1.score == app.JudgeFor(0).Score &&
                p2.score == app.JudgeFor(1).Score && p2.score > 0, "Two linked player records");
            Check("Real dual settlement starts both counters before announcing a winner", Visible("Duel0ResultFeedback") &&
                Visible("Duel1ResultFeedback") && !Visible("SoloResultFeedback") &&
                app.Root.Q<Label>("Duel0ResultScore").text == "0" && app.Root.Q<Label>("Duel1ResultScore").text == "0" &&
                !Visible("DuelCrown0") && !Visible("DuelCrown1") && app.Root.Q<Label>("DuelOutcome").text.Contains("结算中"),
                "Actual dual round wires both independent counters, crown is not shown early");
            yield return WaitFor(() => !app.Root.Q<Label>("DuelOutcome").text.Contains("结算中"), 5);
            Check("Real dual scores animate to the two persisted totals", app.Root.Q<Label>("Duel0ResultScore").text == p1.score.ToString("N0") &&
                app.Root.Q<Label>("Duel1ResultScore").text == p2.score.ToString("N0"), "Both totals use their own judge");
            int actualWinner = DuelResultFeedback.WinnerIndex(p1.score, p2.score);
            if (actualWinner >= 0)
            {
                yield return WaitFor(() => app.Root.Q("DuelWinnerConfetti" + actualWinner).childCount > 0, 2);
                yield return new WaitForSecondsRealtime(.21f);
            }
            yield return Capture("unity-dual-result.png");
            Screen.SetResolution(1280, 720, FullScreenMode.Windowed);
            yield return new WaitForSecondsRealtime(.35f);
            Rect duelPage = app.Root.Q("ResultPage").worldBound;
            Rect duelA = app.Root.Q("ResultPlayer0").worldBound, duelB = app.Root.Q("ResultPlayer1").worldBound;
            Rect retryBounds = Button("Retry").worldBound;
            Check("1280x720 duel cards, winner and navigation fit the window", duelA.width > 200 && duelA.xMax < duelB.xMin &&
                duelPage.Contains(duelA.min) && duelPage.Contains(duelB.max) && duelPage.Contains(retryBounds.max) &&
                (actualWinner < 0 || Visible("DuelCrown" + actualWinner)), "Two readable cards and the replay button at the smaller resolution");
            Check("Large dual result metric grid stays legible in both cards", CheckResultMetrics(0, p1) && CheckResultMetrics(1, p2),
                "Both captions and values retain their own font, size and card boundaries at 1280x720");
            yield return Capture("unity-dual-result-1280.png");
            yield return VerifyDuelPresentation();
            yield return Click("ResultHome");

            yield return VerifyMotionHabits();

            string file = Path.Combine(StoragePaths.DataRoot, "测试曲目.wav");
            WritePcmFixture(file, app.AudioOutput.clip);
            Task<SongEntry> imported = app.Library.ImportAsync(file, CancellationToken.None);
            yield return WaitFor(() => imported.IsCompleted, 30);
            Check("Import Unicode audio via bundled FFmpeg", imported.IsCompletedSuccessfully && imported.Result.duration >= 4, imported.Exception?.ToString() ?? "");
            if (imported.IsCompletedSuccessfully)
            {
                Task<SongEntry> duplicate = app.Library.ImportAsync(file, CancellationToken.None);
                yield return WaitFor(() => duplicate.IsCompleted, 15);
                Check("Duplicate imports resolve to the same song", duplicate.IsCompletedSuccessfully && duplicate.Result == imported.Result, "");
                app.Library.RemoveImported(imported.Result);
                Check("Removing an import preserves its source and hides the copy", File.Exists(file) &&
                    !app.Library.Songs.Contains(imported.Result) && !new UnitySongLibrary().Songs.Any(song => song.id == imported.Result.id), "Reloaded library");
            }
            string invalidAudio = Path.Combine(StoragePaths.DataRoot, "invalid.wav");
            File.WriteAllText(invalidAudio, "This fixture is not audio.");
            Task<SongEntry> rejected = app.Library.ImportAsync(invalidAudio, CancellationToken.None);
            yield return WaitFor(() => rejected.IsCompleted, 12);
            Check("Malformed audio is rejected", rejected.IsFaulted, rejected.Exception?.GetBaseException().Message ?? "");
            Screen.SetResolution(1280, 720, FullScreenMode.Windowed);
            yield return new WaitForSecondsRealtime(.35f);
            CheckHomeHitTargets("1280×720");
            yield return Capture("unity-home-1280.png");
            yield return VerifyStageImpacts();
            string modelFixture = Environment.GetEnvironmentVariable("PULSELINK_VERIFY_BEAT_AUDIO");
            if (!string.IsNullOrWhiteSpace(modelFixture)) yield return VerifyLocalBeat(modelFixture);
            Finish();
        }

        IEnumerator VerifyMotionHabits()
        {
            first?.Dispose(); first = null;
            second?.Dispose(); second = null;
            yield return WaitFor(() => !app.Server.Snapshot(PlayerSlot.One).Connected && !app.Server.Snapshot(PlayerSlot.Two).Connected, 3);
            using (var other = new HabitController(app.Server, 2, "habit-other"))
            {
                using (var original = new HabitController(app.Server, 1, "habit-original"))
                {
                    yield return WaitFor(() => original.Paired && other.Paired, 4);
                    if (!original.Paired || !other.Paired)
                    { Check("Habit fixture pairs on real UDP", false, "Two independent device IDs"); yield break; }
                    yield return Click("TutorialButton");
                    Check("First-time phone tutorial offers optional habits", Visible("TutorialHabits"), "No mandatory training");
                    yield return Click("TutorialHabits");
                    Check("Pairing device list offers untrained/default mode on both devices", Visible("HabitTrain1") &&
                        Visible("HabitTrain2") && !Visible("HabitMode1") && !Visible("HabitMode2"), "Same display name does not imply same device");
                    yield return Click("HabitTrain1");
                    Check("Guided habits start with a stationary baseline", Visible("HabitCalibrationPanel") && HabitText("HabitPrompt").Contains("1.2"), "Fresh baseline on explicit start");
                    yield return WaitFor(() => HabitText("HabitPrompt").StartsWith("↓", StringComparison.Ordinal), 4);
                    yield return Capture("unity-habit-calibration.png");
                    other.Stroke(new Vec3(5, -5, 0));
                    yield return new WaitForSecondsRealtime(.55f);
                    Check("The other device cannot record a habit sample", HabitText("HabitStatus").Contains("0 / 2"), "Only selected device contributes");
                    original.Stroke(new Vec3(0, 0, 9));
                    yield return WaitFor(() => HabitText("HabitStatus").Contains("前后推拉"), 3);
                    Check("Depth is rejected with retry guidance", HabitText("HabitStatus").Contains("前后推拉") && !Visible("HabitDone"), "No profile and no progress");

                    var strokes = new[] { new Vec3(5.5, -5.5, 0), new Vec3(5.5, 5.5, 0), new Vec3(-5.5, -5.5, 0), new Vec3(-5.5, 5.5, 0) };
                    string[] arrows = { "↓", "→", "←", "↑" };
                    yield return HabitSample(original, strokes[0], "1 / 2");
                    yield return HabitSample(original, strokes[0], arrows[1], true);
                    yield return HabitSample(original, strokes[0], "1 / 2");
                    yield return HabitSample(original, strokes[0], "两个方向太相似");
                    Check("Similar directions block application and offer a full retry", Visible("HabitRetry") && !Visible("HabitDone"), "Cannot silently install an ambiguous profile");
                    yield return Click("HabitRetry");
                    for (int i = 0; i < strokes.Length; i++)
                    {
                        yield return WaitFor(() => HabitText("HabitPrompt").StartsWith(arrows[i], StringComparison.Ordinal), 4);
                        yield return HabitSample(original, strokes[i], "1 / 2");
                        yield return HabitSample(original, strokes[i] / 1.1, i + 1 < arrows.Length ? arrows[i + 1] : "四向样本", true);
                    }
                    Check("Eight offset samples complete four-way training", Visible("HabitDone") && Button("HabitDone").enabledInHierarchy, "Independent onset and leading lobe, not the old axis gate");
                    if (!Visible("HabitDone")) { yield return Click("HabitCancel"); yield return Click("ConnectionPanelClose"); yield return Click("TutorialDone"); yield break; }
                    yield return Click("HabitDone");
                    Check("Save enables only that device's personal profile", Button("HabitMode1").text == "切换到默认识别" && !Visible("HabitMode2"), "Per-device preference, not display name or global mode");
                    yield return Click("HabitTrain1");
                    yield return Click("HabitCancel");
                    Check("Cancel keeps the previous profile", Visible("ConnectionPanel") && Button("HabitMode1").text == "切换到默认识别", "No partial update");
                    yield return Click("HabitMode1");
                    Check("Default mode can be restored without deleting samples", Button("HabitMode1").text == "启用个人配置", "Explicit opt-out");
                    yield return Click("ConnectionPanelClose");
                    original.Stroke(strokes[0]);
                    yield return new WaitForSecondsRealtime(.55f);
                    Check("Default mode continues rejecting a diagonal stroke", !app.Root.Q("TutorialAction0").ClassListContains("practiced"), "Same UDP stroke under default axes");
                    yield return Click("TutorialHabits");
                    yield return Click("HabitMode1");
                    yield return Click("ConnectionPanelClose");
                    // Use a note-aligned stroke in gameplay after the normal just-stationary calibration.
                    yield return Click("TutorialDone");
                    yield return Click("SingleMode");
                    yield return Click("ChoosePhone1");
                    yield return Click("StartButton");
                    Check("Personal phone rounds still ask only for the static baseline", Visible("CalibrationPanel") && !Visible("HabitCalibrationPanel"), "No repeated gesture training");
                    yield return WaitFor(() => app.State == PlayState.Playing, 7);
                    if (app.State != PlayState.Playing) { Check("Personal phone round starts", false, app.State.ToString()); yield break; }
                    var note = app.CurrentChart.Notes.FirstOrDefault(item => item.Time > .35);
                    if (note != null)
                    {
                        yield return WaitFor(() => app.AudioOutput.time >= note.Time - .02, 6);
                        original.Stroke(strokes[(int)note.Gesture]);
                        yield return WaitFor(() => app.JudgeFor(0).Score > 0, .8f);
                        Check("A learned off-axis gesture scores in the actual Player", app.JudgeFor(0).Score > 0, "Unmodified Judge receiving a classified UDP stroke");
                    }
                    else Check("Personal scoring note exists", false, "Short test chart has no playable note");
                    if (app.State == PlayState.Playing)
                    {
                        int score = app.JudgeFor(0).Score;
                        original.Dispose();
                        yield return WaitFor(() => app.State == PlayState.Paused, 3);
                        bool waitedForStatic = app.State == PlayState.Paused && !Button("Continue").enabledSelf;
                        using (var duringRound = new HabitController(app.Server, 1, "habit-original"))
                        {
                            yield return WaitFor(() => duringRound.Paired && Button("Continue").enabledSelf, 5);
                            Check("A trained phone reconnects mid-round with static calibration only", waitedForStatic && duringRound.Paired &&
                                Button("Continue").enabledSelf && !Visible("HabitCalibrationPanel") && app.JudgeFor(0).Score == score,
                                "Round reservation and prior score survive the reconnect");
                            if (app.State == PlayState.Paused) yield return Click("QuitRound");
                        }
                    }
                    else if (app.State == PlayState.Finished) yield return Click("ResultHome");
                }
                yield return WaitFor(() => !app.Server.Snapshot(PlayerSlot.One).Connected, 3);
                using (var replacement = new HabitController(app.Server, 1, "habit-replacement"))
                {
                    yield return WaitFor(() => replacement.Paired, 4);
                    yield return Click("NavConnection");
                    Check("Same-name replacement in the trained slot starts in default mode", replacement.Paired && Visible("HabitTrain1") &&
                        !Visible("HabitMode1"), "Device identity, not slot or display string");
                    yield return Click("ConnectionPanelClose");
                }
                yield return WaitFor(() => !app.Server.Snapshot(PlayerSlot.One).Connected, 3);
                using (var returned = new HabitController(app.Server, 1, "habit-original"))
                {
                    yield return WaitFor(() => returned.Paired, 4);
                    yield return Click("NavConnection");
                    Check("Same ID returns with its selected personal mode", returned.Paired && Visible("HabitMode1") &&
                        Button("HabitMode1").text == "切换到默认识别", "Fresh connection, same session-scoped preference");
                    yield return Click("ConnectionPanelClose");
                    yield return Click("InputMode");
                    yield return Click("KeyboardInput");
                    Check("Keyboard tutorial has no habit training entry", !Visible("TutorialHabits"), "Keyboard path remains separate");
                    yield return Click("TutorialDone");
                    yield return Click("NavConnection");
                    Check("Keyboard mode does not expose phone profile controls", !Visible("HabitTrain1") && !Visible("HabitMode1"), "No leakage into keyboard mode");
                    yield return Click("ConnectionPanelClose");
                }
            }
        }

        string HabitText(string name) => app.Root.Q<Label>(name)?.text ?? "";

        IEnumerator HabitSample(HabitController controller, Vec3 vector, string expected, bool prompt = false)
        {
            controller.Stroke(vector);
            yield return WaitFor(() => HabitText(prompt ? "HabitPrompt" : "HabitStatus").Contains(expected), 3);
        }

        // Separate from the default-axis fixture, to leave all previous Player regressions unchanged.
        sealed class HabitController : IDisposable
        {
            readonly UdpClient client = new UdpClient();
            readonly CancellationTokenSource stopping = new CancellationTokenSource();
            readonly int slot;
            readonly Task stream;
            volatile string token;
            double[] nextStroke;
            bool disposed;
            public bool Paired => !string.IsNullOrEmpty(token);

            public HabitController(SensorServer server, int slot, string id)
            {
                this.slot = slot;
                client.Connect(IPAddress.Loopback, server.Port);
                stream = Task.Run(() => Stream(server.Pin, id));
            }

            public void Stroke(Vec3 vector) => Interlocked.Exchange(ref nextStroke, new[] { vector.X, vector.Y, vector.Z });

            async Task Stream(string pin, string id)
            {
                try
                {
                    Send(new Wire { type = "hello", pin = pin, deviceId = id, name = "验证同名手机" });
                    var pending = client.ReceiveAsync();
                    if (await Task.WhenAny(pending, Task.Delay(2700, stopping.Token)).ConfigureAwait(false) != pending) return;
                    token = JsonUtility.FromJson<Wire>(Encoding.UTF8.GetString((await pending.ConfigureAwait(false)).Buffer)).session;
                    if (!Paired) return;
                    long sequence = 0;
                    double[] zero = { 0, 0, 0 }, active = null, rebound = null;
                    int phase = 0;
                    while (!stopping.IsCancellationRequested)
                    {
                        if (active == null)
                        {
                            active = Interlocked.Exchange(ref nextStroke, null);
                            if (active != null) { rebound = active.Select(value => -1.4 * value).ToArray(); phase = 0; }
                        }
                        double[] acceleration = active == null ? zero : phase < 4 ? active : rebound;
                        Send(new Wire { type = "sensor", session = token, seq = sequence++, t = SensorServer.Now, a = acceleration });
                        if (active != null && ++phase >= 7) active = null;
                        await Task.Delay(20, stopping.Token).ConfigureAwait(false);
                    }
                }
                catch (Exception exception) when (exception is OperationCanceledException || exception is SocketException || exception is ObjectDisposedException) { }
            }

            void Send(Wire item)
            {
                item.player = slot;
                byte[] bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(item));
                client.Send(bytes, bytes.Length);
            }

            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                stopping.Cancel();
                try { stream.Wait(500); if (Paired) Send(new Wire { type = "bye", session = token }); }
                catch (SocketException) { }
                client.Dispose();
                stopping.Dispose();
            }

            [Serializable]
            sealed class Wire
            {
                public int v = 1, player;
                public string type = "", pin = "", deviceId = "", name = "", session = "";
                public long seq;
                public double t;
                public double[] a = { 0, 0, 0 }, g = { 0, 0, 0 }, gravity = { 0, 9.81, 0 };
            }
        }

        bool EdgeIsGreen(int index) => Visible("ImpactEdge" + index) && app.Root.Q<Image>("ImpactEdge" + index).tintColor.g > .8f;

        IEnumerator VerifyStageImpacts()
        {
            yield return Click("InputMode");
            yield return Click("KeyboardInput");
            yield return Click("TutorialDone");
            var notes = new List<Note>();
            for (int i = 0; i < 10; i++) notes.Add(new Note(.80 + .39 * i, (Gesture)(i % 4)));
            notes.Add(new Note(5.15, Gesture.SwipeRight));
            notes.Add(new Note(5.84, Gesture.SwipeDown));
            notes.Add(new Note(6.53, Gesture.SwipeUp));
            app.VerificationSetChart(notes);
            yield return Click("SingleMode");
            yield return Click("StartButton");
            yield return WaitFor(() => app.State == PlayState.Playing, 5);
            if (app.State != PlayState.Playing) { Check("Feedback fixture starts on the real audio clock", false, app.State.ToString()); yield break; }

            var stage = app.Stage(0);
            var edge = app.Root.Q<Image>("ImpactEdge0");
            var milestone = app.Root.Q<Label>("ImpactCombo0");
            bool noEarlyPopup = true;
            for (int i = 0; i < 10; i++)
            {
                Note note = notes[i];
                yield return WaitFor(() => app.AudioOutput.time >= note.Time, 2);
                app.VerificationKeyboardGesture(note.Gesture, note.Time - (i == 1 ? .090 : i == 2 ? .145 : 0));
                yield return null;
                if (i < 9) noEarlyPopup &= !Visible("ImpactCombo0");
                if (i == 0)
                {
                    bool strongGreen = app.JudgeFor(0).Results[i]?.Grade == Grade.Perfect && app.JudgeFor(0).Score == 1000 &&
                        EdgeIsGreen(0) && edge.style.opacity.value > .40f && edge.pickingMode == PickingMode.Ignore;
                    double time = app.AudioOutput.time;
                    yield return WaitFor(() => app.AudioOutput.time > time + .041, 1);
                    Rect bounds = app.Root.Q("StageViewport0").worldBound;
                    Check("Perfect sends green edge while play and scoring continue", strongGreen && SameBounds(edge.worldBound, bounds),
                        $"Strong pulse={strongGreen}; edge={edge.worldBound}; viewport={bounds}");
                    Check("Hit lifts and shrinks the specific tile without keeping it judgeable", stage.TryGetDeparture(0, out Vector3 origin, out Vector3 departing, out Vector3 scale) &&
                        departing.y > origin.y + .12f && scale.x < .98f && !stage.TryGetNotePosition(0, out _) && app.JudgeFor(0).Resolved == 1, "Separate visual object after resolution");
                    yield return Capture("unity-impact-hit.png");
                }
                if (i == 1)
                    Check("Great uses a softer green pulse", app.JudgeFor(0).Results[i]?.Grade == Grade.Great && EdgeIsGreen(0) &&
                        edge.style.opacity.value > .10f && edge.style.opacity.value <= .31f, "No additive stacking or Perfect strength");
                if (i == 2)
                    Check("Good keeps local motion without edge flash", app.JudgeFor(0).Results[i]?.Grade == Grade.Good && !Visible("ImpactEdge0") &&
                        stage.TryGetDeparture(i, out _, out _, out _), "Ordinary success receives local feedback");
            }
            double milestoneTime = app.AudioOutput.time;
            yield return WaitFor(() => app.AudioOutput.time >= milestoneTime + .075, 1);
            bool hasAnchor = stage.TryGetDeparture(9, out Vector3 anchor, out _, out _);
            Check("Exactly ten hits create one milestone above the hit tile", noEarlyPopup && app.JudgeFor(0).Combo == 10 &&
                milestone.text == "10 COMBO" && Visible("ImpactCombo0") && milestone.pickingMode == PickingMode.Ignore &&
                hasAnchor && IsAboveProjectedImpact(stage, anchor, milestone.worldBound),
                $"No early popup={noEarlyPopup}; Combo={app.JudgeFor(0).Combo}; anchor={anchor}; label={milestone.worldBound}");
            Check("Milestone departure stretches into a narrow rising tile", stage.TryGetDeparture(9, out Vector3 basePosition, out Vector3 raised, out Vector3 stretched) &&
                basePosition.y < raised.y && stretched.y > stretched.x + .65f && stretched.x < .98f, "Ordinary and milestone hit animations are distinct");
            yield return Capture("unity-impact-combo.png");

            yield return WaitFor(() => app.AudioOutput.time >= notes[10].Time + .08f, 2);
            app.VerificationKeyboardGesture(Gesture.SwipeLeft, app.AudioOutput.time);
            yield return null;
            Check("An unmatched gesture is not a miss before the window expires", app.JudgeFor(0).Results[10] == null && app.JudgeFor(0).Combo == 10 &&
                !Visible("ImpactEdge0"), "No false red pulse");
            yield return WaitFor(() => app.JudgeFor(0).Results[10] != null, 2);
            Check("A timed-out tile gives a red pulse and breaks combo", app.JudgeFor(0).Results[10]?.Grade == Grade.Miss &&
                app.JudgeFor(0).Combo == 0 && Visible("ImpactEdge0") && edge.tintColor.r > .8f && edge.tintColor.g < .3f, "Miss arises from the judge timeout, not the swipe itself");
            yield return WaitFor(() => app.AudioOutput.time >= notes[10].Time + .27f, 2);
            yield return Capture("unity-impact-miss.png");
            yield return WaitFor(() => app.AudioOutput.time >= notes[10].Time + .38f, 2);
            bool hasFallen = stage.TryGetDeparture(10, out Vector3 missStart, out Vector3 fallen, out _);
            Check("Miss slides inward and drops below the track", hasFallen && fallen.y < missStart.y - .07f &&
                fallen.x < missStart.x - .25f, $"Miss origin={missStart}; falling tile={fallen}");
            yield return WaitFor(() => app.AudioOutput.time >= notes[10].Time + .65f, 2);
            Check("Departure and milestone recycle without changing score", !stage.TryGetDeparture(10, out _, out _, out _) &&
                !Visible("ImpactCombo0") && app.JudgeFor(0).Score == 9150, "Score, short-lived object pool and overlay are independent");
            yield return Click("PauseButton");
            yield return Click("QuitRound");
        }

        IEnumerator VerifyLocalBeat(string audioFile)
        {
            Check("Built-in chart does not start external beat analysis", app.VerificationBeatStarts == 0, "Existing built-in experience is unchanged");
            int starts = app.VerificationBeatStarts;
            Task import = app.VerificationImportFromFile(audioFile);
            yield return WaitFor(() => import.IsCompleted, 130);
            SongEntry song = app.Library.Songs.FirstOrDefault(item => !item.BuiltIn && item.title == Path.GetFileNameWithoutExtension(audioFile));
            bool modelSucceeded = import.IsCompletedSuccessfully && song != null && app.Ready && app.CurrentChart.Method == ModelBeatChart.Method;
            Check("Actual imported song uses bundled model", modelSucceeded && app.VerificationBeatStarts == starts + 1,
                $"{app.CurrentChart?.Method}; {app.CurrentChart?.Notes.Count} notes; {app.Error}");
            if (!modelSucceeded) yield break;
            string dir = StoragePaths.SafeSongDirectory(song.id);
            string cache = Path.Combine(dir, LocalBeatAnalysis.CacheName);
            Check("Imported model chart saves alongside a validated beat cache", File.Exists(cache) &&
                DataJson.ChartFromJson(File.ReadAllText(Path.Combine(dir, "chart-" + app.CurrentChart.Difficulty + ".json"))).Method == ModelBeatChart.Method,
                "Beat cache is shared across difficulties, not saved in the game folder");
            if (!File.Exists(cache)) yield break;
            string saved = File.ReadAllText(cache);
            starts = app.VerificationBeatStarts;
            yield return Click("SingleMode");
            yield return Click("Difficulty0");
            yield return WaitFor(() => app.Ready && app.CurrentChart.Difficulty == Difficulty.Easy, 15);
            string indicator = app.Root.Q<Label>("ChartInfo").text;
            Check("Changing difficulty reuses model time stamps and labels the cache", app.Ready && app.CurrentChart.Method == ModelBeatChart.Method &&
                app.CurrentChart.Difficulty == Difficulty.Easy && app.VerificationBeatStarts == starts && indicator.Contains("已缓存") &&
                !indicator.Contains("置信度"), indicator.Replace('\n', ' '));
            yield return Capture("unity-model-beat-import.png");
            yield return Click("StartButton");
            yield return WaitFor(() => app.State == PlayState.Playing, 6);
            Note firstModelNote = app.CurrentChart.Notes[0];
            yield return WaitFor(() => app.AudioOutput.time >= firstModelNote.Time, 9);
            app.VerificationKeyboardGesture(firstModelNote.Gesture, firstModelNote.Time);
            Check("Model timing plays and scores on the existing audio clock", app.State == PlayState.Playing &&
                app.JudgeFor(0).Results[0]?.Grade == Grade.Perfect && app.VerificationBeatStarts == starts,
                $"First chart time {firstModelNote.Time:F3}s; no process started in play");
            yield return Click("PauseButton");
            yield return Click("QuitRound");

            yield return Click("NavSettings");
            var sourceField = app.Root.Q<DropdownField>("BeatSource");
            var bpmField = app.Root.Q<IntegerField>("BpmOverride");
            bpmField.value = 80;
            yield return Click("RegenerateButton");
            yield return WaitFor(() => app.Ready && app.CurrentChart.Method == "spectral-flux/manual-tempo-v1", 10);
            Check("Manual BPM bypasses the local model and preserves its cache", app.CurrentChart.Method == "spectral-flux/manual-tempo-v1" &&
                app.VerificationBeatStarts == starts && File.ReadAllText(cache) == saved, "A fixed BPM keeps its traditional meaning");
            bpmField.value = 0;
            sourceField.index = 1;
            yield return Click("RegenerateButton");
            yield return WaitFor(() => app.Ready && app.CurrentChart.Method == "spectral-flux/autocorrelation-v1", 10);
            Check("Traditional analysis remains selectable", app.CurrentChart.Method == "spectral-flux/autocorrelation-v1" &&
                UserSettings.Load().beatSource == 1 && app.VerificationBeatStarts == starts, "No model program starts in traditional mode");
            sourceField.index = 0;
            yield return Click("RegenerateButton");
            yield return WaitFor(() => app.Ready && app.CurrentChart.Method == ModelBeatChart.Method, 130);
            Check("Explicit reanalysis replaces the stored beat analysis", app.CurrentChart.Method == ModelBeatChart.Method &&
                app.VerificationBeatStarts == starts + 1 && File.Exists(cache), "Reanalysis bypasses the good cache exactly once");
            yield return Click("SettingsPanelClose");

            var absent = new LocalBeatAnalysis(Path.Combine(dir, "missing-model-tool.exe"));
            Task<LoadedSong> load = app.Library.LoadAsync(song, CancellationToken.None);
            yield return WaitFor(() => load.IsCompleted, 20);
            if (!load.IsCompletedSuccessfully) { Check("Model fallback fixture loads", false, load.Exception?.ToString()); yield break; }
            using (LoadedSong loaded = load.Result)
            {
                var cachedTask = new BeatPreparation(absent).CreateAsync(song, loaded, Difficulty.Normal, null, true, false, CancellationToken.None);
                yield return WaitFor(() => cachedTask.IsCompleted, 10);
                Check("A valid beat cache works even when model program is absent", cachedTask.IsCompletedSuccessfully &&
                    cachedTask.Result.chart.Method == ModelBeatChart.Method && absent.Starts == 0, "Persistent cache checked before launching native inference");
                try
                {
                    File.WriteAllText(cache, "{\"variant\":\"untrusted\",\"track\":{}}");
                    var fallback = new BeatPreparation(absent).CreateAsync(song, loaded, Difficulty.Normal, null, true, false, CancellationToken.None);
                    yield return WaitFor(() => fallback.IsCompleted, 10);
                    Check("Bad cache and missing worker fall back to playable classic chart", fallback.IsCompletedSuccessfully &&
                        fallback.Result.chart.Method == "spectral-flux/autocorrelation-v1" && fallback.Result.source.Contains("模型未采用") && absent.Starts == 0,
                        "Broken local analysis does not prevent import");
                }
                finally { File.WriteAllText(cache, saved); }
            }
        }

        bool IsAboveProjectedImpact(RhythmStage3D stage, Vector3 anchor, Rect label)
        {
            Rect box = app.Root.Q("StageViewport0").worldBound;
            Vector3 point = stage.ProjectImpact(anchor + Vector3.up * .5f);
            return Mathf.Abs(label.center.x - (box.x + box.width * point.x)) < 24 &&
                label.center.y < box.y + box.height * (1 - point.y) - 10;
        }

        static bool HasStageScenery(StageScenery scenery)
        {
            if (scenery == null || !scenery.gameObject.activeInHierarchy) return false;
            var floor = scenery.transform.Find("Floor/Indigo Floor");
            var rings = scenery.transform.Find("Judgment Rings");
            var lanes = scenery.transform.Find("Lanes");
            if (floor == null || rings == null || lanes == null || lanes.childCount != 4 || rings.childCount == 0) return false;
            for (int i = 0; i < 4; i++)
            {
                var pad = scenery.Pad(i);
                var rail = lanes.GetChild(i).Find("Incoming Rail");
                if (pad == null || pad.GetComponent<MeshFilter>()?.sharedMesh == null || pad.sharedMaterial == null ||
                    rail == null || rail.GetComponent<MeshFilter>()?.sharedMesh == null) return false;
            }
            return scenery.GetComponentsInChildren<MeshRenderer>().All(renderer =>
                renderer.gameObject.layer == 30 && renderer.sharedMaterial != null && renderer.GetComponent<MeshFilter>()?.sharedMesh != null);
        }

        void CheckHomeHitTargets(string resolution)
        {
            string[] names = { "Shop", "SingleMode", "DualMode", "InputMode", "TutorialButton", "NavConnection",
                "NavLibrary", "NavSettings", "ExitGame" };
            var boxes = new List<Rect>();
            var issues = new List<string>();
            Rect canvas = app.Root.worldBound;
            foreach (string name in names)
            {
                Button button = Button(name);
                if (button == null || !Visible(name)) { issues.Add(name + " missing or hidden"); continue; }
                Rect bounds = button.worldBound;
                if (bounds.width <= 0 || bounds.height <= 0 || !canvas.Contains(bounds.min) ||
                    bounds.xMax > canvas.xMax || bounds.yMax > canvas.yMax || boxes.Any(previous => previous.Overlaps(bounds)))
                    issues.Add(name + " outside the window or overlapping another button");
                boxes.Add(bounds);
                if (!button.enabledInHierarchy) continue;
                VisualElement picked = app.Root.panel.Pick(bounds.center);
                while (picked != null && picked != button) picked = picked.parent;
                if (picked != button) issues.Add(name + " cannot receive a pointer hit at its center");
            }
            Check(resolution + " home buttons fit and accept pointer hits", issues.Count == 0, string.Join("; ", issues));
            Rect hero = app.Root.Q("Hero").worldBound;
            Rect motion = app.Root.Q("HomeMotionLayer").worldBound;
            Check(resolution + " home background and motion reach every window edge", SameBounds(hero, canvas) && SameBounds(motion, canvas),
                $"Canvas {canvas}, background {hero}");
            Check(resolution + " home icon-only buttons have transparent fill and no border", new[] { "Shop", "NavSettings", "ExitGame" }.All(name => IsBareIcon(Button(name))),
                "No visual chrome; retained pointer targets");
        }

        static bool SameBounds(Rect a, Rect b) => Vector2.Distance(a.min, b.min) < 1.5f && Vector2.Distance(a.max, b.max) < 1.5f;

        bool CheckResultMetrics(int index, SavedResult result)
        {
            Rect card = app.Root.Q("ResultPlayer" + index).worldBound;
            string[] ids = { "MaxCombo" + index, "Accuracy" + index, "Grade" + index + "-0", "Grade" + index + "-1", "Grade" + index + "-2", "Grade" + index + "-3" };
            string[] values = { result.maxCombo.ToString("N0"), $"{result.accuracy:F1}%", result.perfect.ToString("N0"),
                result.great.ToString("N0"), result.good.ToString("N0"), result.miss.ToString("N0") };
            for (int i = 0; i < ids.Length; i++)
            {
                Label value = app.Root.Q<Label>(ids[i] + "Value"), caption = app.Root.Q<Label>(ids[i] + "Caption");
                if (value == null || caption == null || value.text != values[i] || value.resolvedStyle.fontSize < 30 ||
                    caption.resolvedStyle.fontSize < 21 || !UsesPixelFont(value, "PixelifyUI") ||
                    !UsesPixelFont(caption, i < 2 ? "FusionPixelUI" : "PixelifyUI") ||
                    !card.Contains(value.worldBound.min) || !card.Contains(value.worldBound.max) ||
                    !card.Contains(caption.worldBound.min) || !card.Contains(caption.worldBound.max)) return false;
            }
            return true;
        }

        static bool UsesPixelFont(VisualElement element, string name)
        {
            var font = Resources.Load<UnityEngine.TextCore.Text.FontAsset>("Fonts/" + name);
            return font != null && element != null && element.resolvedStyle.unityFontDefinition.fontAsset == font &&
                font.fallbackFontAssetTable != null && font.fallbackFontAssetTable.Any(asset => asset != null && asset.name == "NotoFallback");
        }

        IEnumerator VerifyDuelPresentation()
        {
            // Exercise outcomes independently of the variable timing of the two UDP players.
            var fixture = new VisualElement { name = "VerifiedDuelFixture", pickingMode = PickingMode.Ignore };
            fixture.AddToClassList("duel-result");
            fixture.style.display = DisplayStyle.None;
            var cards = new[] { new VisualElement(), new VisualElement() };
            var outcome = new Label();
            foreach (VisualElement card in cards) { card.Add(new Label("测试玩家")); fixture.Add(card); }
            fixture.Add(outcome);
            app.Root.Add(fixture);
            var duel = new DuelResultFeedback(cards, outcome);
            var firstData = new PulseLinkPlayerView { Title = "玩家 1", Score = 8000, Accuracy = 80 };
            var secondData = new PulseLinkPlayerView { Title = "玩家 2", Score = 5200, Accuracy = 52 };
            int bursts = 0;
            duel.Victory += () => bursts++;
            duel.Present(firstData, secondData);
            Check("Victory is decided by total score, not trophy or another tiebreak", DuelResultFeedback.WinnerIndex(1, 2) == 1 &&
                DuelResultFeedback.WinnerIndex(2, 1) == 0 && DuelResultFeedback.WinnerIndex(2, 2) == -1 && DuelResultFeedback.WinnerIndex(0, 0) == -1,
                "Either side can win; equal totals stay tied even at zero");
            yield return WaitFor(() => outcome.text == "玩家 1 胜利", 5);
            var crown0 = cards[0].Q<Image>("DuelCrown0");
            var crown1 = cards[1].Q<Image>("DuelCrown1");
            Check("Both dual cards retain their own award and only winner gets crown", outcome.text == "玩家 1 胜利" &&
                cards[0].Q<Image>("Duel0ResultTrophyIcon").image == Resources.Load<Texture2D>("Feedback/Icons/TrophyGold") &&
                cards[1].Q<Image>("Duel1ResultTrophyIcon").image == Resources.Load<Texture2D>("Feedback/Icons/TrophySilver") &&
                crown0.image == Resources.Load<Texture2D>("Feedback/Icons/DuelCrown") && crown0.style.display.value == DisplayStyle.Flex &&
                crown1.style.display.value == DisplayStyle.None, "80% earns gold, 52% earns silver; win is a distinct mark");
            var paper0 = cards[0].Q("DuelWinnerConfetti0");
            var paper1 = cards[1].Q("DuelWinnerConfetti1");
            Check("Duel waits for crown animation before releasing paper", paper0.childCount == 0 && paper1.childCount == 0 && bursts == 0,
                "Roll both totals, drop crown, then burst");
            yield return WaitFor(() => bursts > 0, 2);
            Check("Duel celebration is emitted once and entirely within the winning card", bursts == 1 && paper0.childCount == 38 && paper1.childCount == 0 &&
                paper0.Children().All(child => child.pickingMode == PickingMode.Ignore) && cards[1].Q("Duel1ResultConfetti").childCount == 0,
                "The runner-up never emits confetti");
            duel.Reset();
            Check("Duel replay clears the old crown and paper immediately", paper0.childCount == 0 && crown0.style.display.value == DisplayStyle.None && outcome.text == "",
                "Reset cancels an in-flight animation");
            duel.Present(secondData, secondData);
            yield return WaitFor(() => outcome.text.Contains("平局"), 5);
            Check("Equal dual totals end in a tie with no crown or paper", outcome.text == "平局 · 双方同分" &&
                crown0.style.display.value == DisplayStyle.None && crown1.style.display.value == DisplayStyle.None &&
                paper0.childCount + paper1.childCount == 0 && bursts == 1, "Awards remain personal; tie is not a victory");
            duel.Reset();
            fixture.RemoveFromHierarchy();
        }

        static bool IsBareIcon(Button button)
        {
            if (button == null || !button.ClassListContains("art-icon-only") || button.Q<Image>()?.image == null) return false;
            var style = button.resolvedStyle;
            return style.backgroundColor.a == 0 && style.borderLeftWidth == 0 && style.borderRightWidth == 0 &&
                style.borderTopWidth == 0 && style.borderBottomWidth == 0 && button.worldBound.height > 30;
        }

        Button Button(string name) => app.Root.Q<Button>(name);
        bool Visible(string name)
        {
            VisualElement element = app.Root.Q(name);
            if (element == null) return false;
            for (VisualElement current = element; current != null; current = current.parent)
                if (current.style.display.value == DisplayStyle.None || current.resolvedStyle.display == DisplayStyle.None) return false;
            return true;
        }

        IEnumerator Click(string name)
        {
            Button button = Button(name);
            if (button == null || !Visible(name) || !button.enabledInHierarchy)
            {
                Check("Button " + name, false, "Button is absent, hidden or disabled");
                yield break;
            }
            if (InvokeClick == null) { Check("UI Toolkit click callback", false, "Missing Clickable.Invoke"); yield break; }
            using (var click = NavigationSubmitEvent.GetPooled()) InvokeClick.Invoke(button.clickable, new object[] { click });
            yield return new WaitForSecondsRealtime(.13f);
        }

        static IEnumerator WaitFor(Func<bool> predicate, float seconds)
        {
            float deadline = Time.realtimeSinceStartup + seconds;
            while (!predicate() && Time.realtimeSinceStartup < deadline) yield return null;
        }

        sealed class LocalController : IDisposable
        {
            readonly UdpClient client = new UdpClient();
            readonly CancellationTokenSource stopping = new CancellationTokenSource();
            readonly Task sending;
            readonly int slot;
            volatile string token = "";
            int swipe;
            public bool Paired => token.Length > 0;

            public LocalController(SensorServer server, int slot)
            {
                this.slot = slot;
                client.Connect(IPAddress.Loopback, server.Port);
                sending = Task.Run(() => Stream(server.Pin));
            }

            public void Swipe(Gesture direction) => Interlocked.Exchange(ref swipe, (int)direction + 1);

            async Task Stream(string pin)
            {
                try
                {
                    Send(new Datagram { type = "hello", pin = pin, deviceId = "fixture-phone-" + slot, name = "验证手机 " + slot });
                    Task<UdpReceiveResult> pending = client.ReceiveAsync();
                    if (await Task.WhenAny(pending, Task.Delay(2500, stopping.Token)).ConfigureAwait(false) != pending) return;
                    UdpReceiveResult reply = await pending.ConfigureAwait(false);
                    token = JsonUtility.FromJson<Datagram>(Encoding.UTF8.GetString(reply.Buffer)).session ?? "";
                    if (token.Length == 0) return;
                    long sequence = 0;
                    while (!stopping.IsCancellationRequested)
                    {
                        int direction = Interlocked.Exchange(ref swipe, 0) - 1;
                        double x = direction == (int)Gesture.SwipeRight ? 15 : direction == (int)Gesture.SwipeLeft ? -15 : 0;
                        double y = direction == (int)Gesture.SwipeUp ? 15 : direction == (int)Gesture.SwipeDown ? -15 : 0;
                        Send(new Datagram { type = "sensor", session = token, seq = sequence++, t = SensorServer.Now, a = new[] { x, y, 0d } });
                        await Task.Delay(20, stopping.Token).ConfigureAwait(false);
                    }
                }
                catch (Exception exception) when (exception is OperationCanceledException || exception is SocketException || exception is ObjectDisposedException) { }
            }

            void Send(Datagram value)
            {
                value.player = slot;
                byte[] bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(value));
                client.Send(bytes, bytes.Length);
            }

            public void Dispose()
            {
                if (stopping.IsCancellationRequested) return;
                stopping.Cancel();
                try
                {
                    sending.Wait(500);
                    if (Paired) Send(new Datagram { type = "bye", session = token });
                }
                catch (SocketException) { }
                client.Dispose();
                stopping.Dispose();
            }

            [Serializable]
            sealed class Datagram
            {
                public int v = 1, player;
                public string type = "", session = "", pin = "", deviceId = "", name = "";
                public long seq;
                public double t;
                public double[] a = { 0, 0, 0 }, g = { 0, 0, 0 }, gravity = { 0, 9.81, 0 };
            }
        }

        static bool RenderTextureHasColor(RenderTexture target)
        {
            if (target == null || !target.IsCreated()) return false;
            RenderTexture previous = RenderTexture.active;
            Texture2D sample = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            try
            {
                RenderTexture.active = target;
                sample.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0); sample.Apply();
                int vividPixels = 0;
                Color32[] pixels = sample.GetPixels32();
                for (int i = 0; i < pixels.Length; i += 53)
                {
                    int maximum = Math.Max(pixels[i].r, Math.Max(pixels[i].g, pixels[i].b));
                    int minimum = Math.Min(pixels[i].r, Math.Min(pixels[i].g, pixels[i].b));
                    if (maximum > 80 && maximum - minimum > 35) vividPixels++;
                }
                return vividPixels > 20;
            }
            finally { RenderTexture.active = previous; Destroy(sample); }
        }

        static string DecodePairingQr(Texture2D texture)
        {
            if (texture == null) return null;
            Color32[] pixels = texture.GetPixels32();
            var bytes = new byte[pixels.Length];
            for (int y = 0; y < texture.height; y++)
                for (int x = 0; x < texture.width; x++)
                {
                    byte value = pixels[(texture.height - 1 - y) * texture.width + x].r;
                    if ((x < 4 || y < 4 || x >= texture.width - 4 || y >= texture.height - 4) && value != 255) return null;
                    bytes[y * texture.width + x] = value;
                }
            var reader = new ZXing.BarcodeReaderGeneric();
            reader.Options.PureBarcode = true;
            return reader.Decode(bytes, texture.width, texture.height, ZXing.RGBLuminanceSource.BitmapFormat.Gray8)?.Text;
        }

        IEnumerator Capture(string name)
        {
            // Let UI Toolkit apply navigation and layout before reading the rendered frame.
            yield return null;
            yield return new WaitForEndOfFrame();
            string path = Path.Combine(output, name);
            Texture2D capture = ScreenCapture.CaptureScreenshotAsTexture();
            if (capture == null) { Check("Screenshot " + name, false, "No rendered texture"); yield break; }
            Color32[] pixels = capture.GetPixels32();
            byte darkest = 255, brightest = 0;
            for (int i = 0; i < pixels.Length; i += 97)
            {
                byte light = Math.Max(pixels[i].r, Math.Max(pixels[i].g, pixels[i].b));
                darkest = Math.Min(darkest, light); brightest = Math.Max(brightest, light);
            }
            File.WriteAllBytes(path, capture.EncodeToPNG());
            Destroy(capture);
            Check("Screenshot " + name, brightest > 80 && brightest - darkest > 50, "Rendered pixels checked for nonblank content");
        }
        void Check(string name, bool passed, string detail)
        {
            report.tests.Add(new PlayerCheck { name = name, status = passed ? "PASS" : "FAIL", detail = detail });
            if (passed) report.passed++; else report.failed++;
            Debug.Log("[PulseLink verify] " + (passed ? "PASS " : "FAIL ") + name + " · " + detail);
        }
        void Finish()
        {
            first?.Dispose();
            second?.Dispose();
            report.created = DateTimeOffset.Now.ToString("o");
            report.engine = Application.unityVersion;
            report.dataRoot = StoragePaths.DataRoot;
            report.physicalAndroidTest = "NOT_RUN";
            AtomicFile.Write(Path.Combine(output, "player-tests.json"), JsonUtility.ToJson(report, true));
            Application.Quit(report.failed == 0 ? 0 : 1);
        }
        static void WritePcmFixture(string path, AudioClip clip)
        {
            float[] samples = new float[clip.samples * clip.channels]; clip.GetData(samples, 0);
            using (var stream = File.Create(path))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(System.Text.Encoding.ASCII.GetBytes("RIFF")); writer.Write(36 + samples.Length * 2);
                writer.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt ")); writer.Write(16); writer.Write((short)1); writer.Write((short)clip.channels);
                writer.Write(clip.frequency); writer.Write(clip.frequency * clip.channels * 2); writer.Write((short)(clip.channels * 2)); writer.Write((short)16);
                writer.Write(System.Text.Encoding.ASCII.GetBytes("data")); writer.Write(samples.Length * 2);
                foreach (float sample in samples) writer.Write((short)(Mathf.Clamp(sample, -1, 1) * 32767));
            }
        }
    }
    [Serializable] public sealed class PlayerReport
    {
        public string created, engine, dataRoot, physicalAndroidTest;
        public int passed, failed;
        public List<PlayerCheck> tests = new List<PlayerCheck>();
    }
    [Serializable] public sealed class PlayerCheck { public string name, status, detail; }
}
