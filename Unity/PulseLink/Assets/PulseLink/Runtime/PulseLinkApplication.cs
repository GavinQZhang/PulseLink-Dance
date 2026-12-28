using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using PulseLink.Core;
using PulseLink.UnityUI;
using UnityEngine;
using UnityEngine.UIElements;

namespace PulseLink.UnityRuntime
{
    [DisallowMultipleComponent]
    public sealed class PulseLinkApplication : MonoBehaviour
    {
        static readonly PlayerSlot[] NoPhones = Array.Empty<PlayerSlot>();
        static readonly PlayerSlot[] BothPhones = { PlayerSlot.One, PlayerSlot.Two };
        static readonly int[] FrameRates = { 30, 60, 120, -1 };
        static readonly FullScreenMode[] DisplayModes = { FullScreenMode.Windowed, FullScreenMode.FullScreenWindow, FullScreenMode.ExclusiveFullScreen };
        const double CountdownSeconds = 3;

        public static PulseLinkApplication Instance { get; private set; }
        public bool Ready => chart != null && loaded != null && library != null && !busy &&
            preparedSong == library.Songs[selectedSong] && chart.Difficulty == (Difficulty)settings.difficulty;
        public string Error { get; private set; } = "";
        public PlayState State { get; private set; } = PlayState.Lobby;
        public Chart CurrentChart => chart;
        public AudioSource AudioOutput => audioOutput;
        public UnitySongLibrary Library => library;
        public VisualElement Root { get; private set; }
        internal SensorServer Server => server;
        internal PulseLinkView View => view;
        internal RhythmStage3D Stage(int index) => stages[index];
        internal Judge JudgeFor(int index) => players[index].Judge;

        readonly ConcurrentQueue<SensorFrame> frames = new ConcurrentQueue<SensorFrame>();
        readonly Queue<SensorFrame> trace = new Queue<SensorFrame>();
        readonly Phone[] phones = { new Phone(PlayerSlot.One), new Phone(PlayerSlot.Two) };
        readonly RhythmStage3D[] stages = new RhythmStage3D[2];
        readonly PulseLinkGameFrame[] gameFrames = new PulseLinkGameFrame[2];
        readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        SensorServer server;
        UnitySongLibrary library;
        LocalBeatAnalysis localBeat;
        BeatPreparation beatPreparation;
        PulseLinkView view;
        PanelSettings panel;
        AudioSource audioOutput, menuAudio, effects, uiEffects;
        AudioClip hitSound, generatedHit, countSound, perfectAccent, missSound;
        double lastMissSoundAt = -100;
        AudioClip[] clickSounds, celebrationVoices, celebrationAccents;
        readonly System.Random feedbackRandom = new System.Random();
        int lastClickSound = -1;
        LoadedSong loaded;
        UserSettings settings;
        Chart chart;
        SongEntry preparedSong, pendingDeletion;
        PulseLinkSongView[] songs = Array.Empty<PulseLinkSongView>();
        RoundPlayer[] players = Array.Empty<RoundPlayer>();
        PlayerSlot[] selectedPhones = NoPhones;
        Vector2Int[] resolutions;
        int resolutionIndex, selectedSong, bpmOverride, tutorialMask, roundOffsetMs;
        string chartSource = "";
        double countdownEnd, acceptAfter, songTime, lastRender;
        static readonly PairingQr.Endpoint[] verificationEndpoints = {
            new PairingQr.Endpoint(IPAddress.Parse("192.168.1.20"), "Test Wi-Fi", 0),
            new PairingQr.Endpoint(IPAddress.Parse("10.0.0.8"), "Test Ethernet", 1)
        };
        PairingQr.Endpoint[] pairingEndpoints = Array.Empty<PairingQr.Endpoint>();
        string[] pairingLabels = Array.Empty<string>();
        int pairingIndex = -1;
        string pairingPayload;
        Texture2D pairingTexture;
        double nextPairingRefresh;
        string notice = "正在准备曲库…", pauseReason = "", overlay = "", returnOverlay = "";
        bool busy, closing, resumeAudio, calibratingRound, selectingSong, connectingFromTutorial, needsInput = true;

        readonly Dictionary<string, HabitPreference> habitByDevice = new Dictionary<string, HabitPreference>(StringComparer.Ordinal);
        MotionRecognizer.HabitTraining habitTraining;
        Phone habitPhone;
        string habitDeviceId, habitReturnOverlay;
        bool habitInterrupted;

        sealed class HabitPreference
        {
            public MotionRecognizer.HabitProfile Profile;
            public bool Enabled;
        }

        sealed class Phone
        {
            public readonly PlayerSlot Slot;
            public readonly MotionRecognizer Motion = new MotionRecognizer();
            public ServerStatus Status;
            public bool Ready => Status.Connected && Motion.Calibrated;
            public Phone(PlayerSlot slot) { Slot = slot; }
        }

        sealed class RoundPlayer
        {
            public readonly PlayerSlot? Slot;
            public readonly Judge Judge;
            public readonly PulseLinkGameFrame Frame;
            public double LastHitAt = -100;

            public RoundPlayer(PlayerSlot? slot, Chart chart)
            {
                Slot = slot;
                Judge = new Judge(chart);
                Frame = new PulseLinkGameFrame
                {
                    Notes = chart.Notes.Select(note => new PulseLinkNoteView { Time = note.Time, Gesture = (int)note.Gesture }).ToArray()
                };
            }
        }

        // Legacy bootstrap retained in source; DanceGame owns the integrated build.
        static void Bootstrap()
        {
            if (FindFirstObjectByType<PulseLinkApplication>() == null)
                new GameObject("PulseLink Application").AddComponent<PulseLinkApplication>();
        }

        void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            try
            {
                StoragePaths.Initialize();
                settings = UserSettings.Load();
                localBeat = new LocalBeatAnalysis(Path.Combine(Application.streamingAssetsPath, "Tools", "BeatThis", "beatthis.exe"));
                beatPreparation = new BeatPreparation(localBeat);
                foreach (Phone phone in phones) phone.Motion.Sensitivity = settings.sensitivity / 100d;
                Application.runInBackground = true;
                PrepareDisplaySettings();
                PrepareAudio();
                PrepareMainCamera();
                panel = ScriptableObject.CreateInstance<PanelSettings>();
                panel.themeStyleSheet = Resources.Load<ThemeStyleSheet>("PulseLinkTheme");
                panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                panel.referenceResolution = new Vector2Int(1500, 900);
                panel.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
                panel.match = .5f;
                var document = gameObject.AddComponent<UIDocument>();
                document.panelSettings = panel;
                Root = document.rootVisualElement;
                int[] values = { settings.menuVolume, settings.gameVolume, settings.effectsVolume, settings.vibration, settings.offset,
                    settings.sensitivity, settings.frameRate, settings.displayMode, resolutionIndex, settings.beatSource };
                view = new PulseLinkView(Root, values, resolutions.Select(size => $"{size.x} × {size.y}").ToArray());
                view.ActionRequested += Dispatch;
                view.SongSelected += SelectSong;
                view.DifficultySelected += ChangeDifficulty;
                view.SettingChanged += ChangeSetting;
                view.PairingEndpointSelected += SelectPairingEndpoint;
                view.ButtonClicked += PlayClickSound;
                view.ResultTick += () => PlayUiFeedback(countSound, .38f);
                view.ResultFinished += PlayTrophyCelebration;
                view.DuelVictory += () => PlayTrophyCelebration(SoloResultFeedback.TrophyTier.Gold);
                ShowOverlay("InputPanel");
                stages[0] = CreateStage(0);
                try
                {
                    server = new SensorServer(StoragePaths.VerificationMode ? 0 : PairingQr.Port);
                    server.FrameReceived += value => { if (frames.Count < 400) frames.Enqueue(value); };
                }
                catch (SocketException exception)
                {
                    notice = "手机连接端口不可用。可选择键盘模式。";
                    Debug.LogWarning(exception.Message);
                }
                if (StoragePaths.VerificationMode) gameObject.AddComponent<PlayerVerification>();
            }
            catch (Exception exception)
            {
                Error = exception.ToString();
                Debug.LogException(exception);
            }
        }

        void RefreshPairingEndpoints()
        {
            nextPairingRefresh = SensorServer.Now + 2;
            var available = StoragePaths.VerificationMode ? verificationEndpoints : PairingQr.LocalEndpoints();
            if (!available.Select(item => item.Label).SequenceEqual(pairingEndpoints.Select(item => item.Label)))
            {
                var previous = pairingIndex < 0 ? null : pairingEndpoints[pairingIndex].Address;
                pairingEndpoints = available;
                pairingLabels = available.Select(item => item.Label).ToArray();
                pairingIndex = System.Array.FindIndex(available, item => item.Address.Equals(previous));
                if (pairingIndex < 0 && available.Length > 0) pairingIndex = 0;
            }
            UpdatePairingQr();
        }

        void SelectPairingEndpoint(int index)
        {
            if (overlay != "ConnectionPanel" || index < 0 || index >= pairingEndpoints.Length) return;
            pairingIndex = index;
            UpdatePairingQr();
            RenderView();
        }

        void UpdatePairingQr()
        {
            // Verification uses an isolated random UDP port. Render a non-live fixture QR for screenshot/decoder tests.
            int port = StoragePaths.VerificationMode ? PairingQr.Port : server?.Port ?? 0;
            string pin = StoragePaths.VerificationMode ? "038271" : server?.Pin;
            string payload = server != null && pairingIndex >= 0 ? PairingQr.Payload(pairingEndpoints[pairingIndex].Address, port, pin) : null;
            if (string.Equals(pairingPayload, payload, StringComparison.Ordinal)) return;
            if (pairingTexture != null) Destroy(pairingTexture);
            pairingPayload = payload;
            pairingTexture = null;
            if (payload == null) return;
            try { pairingTexture = PairingQr.MakeTexture(payload); }
            catch (Exception) { Debug.LogWarning("配对二维码无法生成，请使用手动连接。"); }
        }

        async void Start()
        {
            if (view == null) return;
            await RunBusy("正在准备内置音乐与动作谱面…", async () =>
            {
                library = new UnitySongLibrary();
                RefreshSongs();
                selectedSong = UnityEngine.Random.Range(0, library.Songs.Count);
                await PrepareSong();
            });
        }

        bool Idle => !busy && State == PlayState.Lobby;
        bool RoundActive => State == PlayState.Countdown || State == PlayState.Playing || State == PlayState.Paused;
        bool SettingsAvailable => State == PlayState.Lobby || State == PlayState.Paused;
        Phone GetPhone(PlayerSlot slot) => phones[(int)slot - 1];
        bool AllConnected => selectedPhones.All(slot => GetPhone(slot).Status.Connected);
        bool AllCalibrated => selectedPhones.All(slot => GetPhone(slot).Ready);
        double AudioTime => audioOutput.clip == null ? 0 : audioOutput.timeSamples / (double)audioOutput.clip.frequency;

        RhythmStage3D CreateStage(int index)
        {
            var stageObject = new GameObject("PulseLink stage " + (index + 1));
            stageObject.transform.SetParent(transform, false);
            var stage = stageObject.AddComponent<RhythmStage3D>();
            stage.Initialize(index);
            return stage;
        }

        void PrepareMainCamera()
        {
            if (Camera.main != null) return;
            var cameraObject = new GameObject("Main Camera") { tag = "MainCamera" };
            cameraObject.transform.SetParent(transform, false);
            var camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.cullingMask &= ~(1 << 30);
            camera.backgroundColor = new Color(.027f, .059f, .125f);
            cameraObject.AddComponent<AudioListener>();
        }

        void PrepareDisplaySettings()
        {
            var sizes = Screen.resolutions.Select(value => new Vector2Int(value.width, value.height))
                .Where(size => size.x >= 960 && size.y >= 540).Distinct().ToList();
            var current = new Vector2Int(Math.Max(960, Screen.width), Math.Max(540, Screen.height));
            if (!sizes.Contains(current)) sizes.Add(current);
            resolutions = sizes.OrderBy(size => size.x).ThenBy(size => size.y).ToArray();
            var saved = new Vector2Int(settings.width, settings.height);
            resolutionIndex = Array.IndexOf(resolutions, saved);
            bool hasSavedResolution = resolutionIndex >= 0;
            if (!hasSavedResolution) resolutionIndex = Array.IndexOf(resolutions, current);
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = FrameRates[settings.frameRate];
            if (!StoragePaths.VerificationMode && (hasSavedResolution || settings.displayMode != 0)) ApplyResolution();
        }

        void ApplyResolution()
        {
            Vector2Int size = resolutions[resolutionIndex];
            Screen.SetResolution(size.x, size.y, DisplayModes[settings.displayMode]);
        }

        void PrepareAudio()
        {
            audioOutput = gameObject.AddComponent<AudioSource>();
            menuAudio = gameObject.AddComponent<AudioSource>();
            effects = gameObject.AddComponent<AudioSource>();
            uiEffects = gameObject.AddComponent<AudioSource>();
            foreach (AudioSource source in new[] { audioOutput, menuAudio, effects, uiEffects }) source.playOnAwake = false;
            menuAudio.clip = Resources.Load<AudioClip>("Songs/Neon Steps");
            menuAudio.loop = true;
            clickSounds = Enumerable.Range(1, 5).Select(index => Resources.Load<AudioClip>($"Feedback/Audio/click_{index:000}"))
                .Where(clip => clip != null).ToArray();
            hitSound = Resources.Load<AudioClip>("Feedback/Audio/hit");
            countSound = Resources.Load<AudioClip>("Feedback/Audio/count");
            perfectAccent = GenerateImpactTone("Perfect accent", .076, 1580, 1140);
            missSound = GenerateImpactTone("Combo break", .14, 205, 105);
            celebrationVoices = LoadFeedbackClips("confirmation_001", "confirmation_002", "confirmation_003", "confirmation_004");
            celebrationAccents = LoadFeedbackClips("glass_002", "glass_003", "pluck_001", "pluck_002");
            if (hitSound == null) hitSound = generatedHit = GenerateHitSound();
            ApplyVolume();
            if (!StoragePaths.VerificationMode && menuAudio.clip != null) menuAudio.Play();
        }

        static AudioClip GenerateHitSound()
        {
            const int rate = 24000;
            var wave = new float[rate / 12];
            for (int i = 0; i < wave.Length; i++)
            {
                double seconds = i / (double)rate;
                double envelope = Math.Min(1, i / 70d) * Math.Pow(1 - i / (double)wave.Length, 3);
                wave[i] = (float)((Math.Sin(seconds * 2 * Math.PI * 780) + .30 * Math.Sin(seconds * 2 * Math.PI * 1170)) * envelope * .38);
            }
            var clip = AudioClip.Create("PulseLink hit tone", wave.Length, 1, rate, false);
            clip.SetData(wave, 0);
            return clip;
        }

        static AudioClip GenerateImpactTone(string name, double duration, double startHz, double endHz)
        {
            const int rate = 24000;
            var wave = new float[(int)(rate * duration)];
            double phase = 0;
            for (int i = 0; i < wave.Length; i++)
            {
                double t = i / (double)wave.Length;
                phase += 2 * Math.PI * (startHz + (endHz - startHz) * t) / rate;
                double envelope = Math.Min(1, i / 90d) * Math.Pow(1 - t, 2.8);
                wave[i] = (float)((Math.Sin(phase) + .17 * Math.Sin(phase * 2)) * envelope * .34);
            }
            var clip = AudioClip.Create(name, wave.Length, 1, rate, false);
            clip.SetData(wave, 0);
            return clip;
        }

        void PlayClickSound()
        {
            if (clickSounds.Length == 0) return;
            int index = feedbackRandom.Next(clickSounds.Length);
            if (clickSounds.Length > 1 && lastClickSound >= 0)
            {
                index = feedbackRandom.Next(clickSounds.Length - 1);
                if (index >= lastClickSound) index++;
            }
            lastClickSound = index;
            PlayUiFeedback(clickSounds[index], .55f);
        }

        static AudioClip[] LoadFeedbackClips(params string[] names) => names
            .Select(name => Resources.Load<AudioClip>("Feedback/Audio/" + name)).Where(clip => clip != null).ToArray();

        void PlayTrophyCelebration(SoloResultFeedback.TrophyTier tier)
        {
            if (tier == SoloResultFeedback.TrophyTier.None) return;
            if (celebrationVoices.Length > 0) PlayUiFeedback(celebrationVoices[feedbackRandom.Next(celebrationVoices.Length)], .46f);
            if (celebrationAccents.Length > 0) PlayUiFeedback(celebrationAccents[feedbackRandom.Next(celebrationAccents.Length)], .24f);
        }

        void PlayUiFeedback(AudioClip clip, float gain)
        {
            if (clip != null && !StoragePaths.VerificationMode && uiEffects.volume > 0) uiEffects.PlayOneShot(clip, gain);
        }

        void ApplyVolume()
        {
            menuAudio.volume = StoragePaths.VerificationMode ? 0 : settings.menuVolume / 100f;
            audioOutput.volume = StoragePaths.VerificationMode ? 0 : settings.gameVolume / 100f;
            effects.volume = uiEffects.volume = StoragePaths.VerificationMode ? 0 : settings.effectsVolume / 100f;
        }

        async Task RunBusy(string message, Func<Task> work, string success = "")
        {
            if (busy || closing) return;
            busy = true;
            Error = "";
            notice = message;
            RenderView();
            try
            {
                await work();
                if (!closing) notice = success;
            }
            catch (OperationCanceledException) when (closing) { }
            catch (Exception exception)
            {
                if (!closing) ReportError(exception);
            }
            finally
            {
                busy = false;
                if (!closing) RenderView();
            }
        }

        Task PrepareSong() => PrepareSong(false);

        async Task PrepareSong(bool forceBeatAnalysis)
        {
            if (bpmOverride != 0 && (bpmOverride < 40 || bpmOverride > 240))
                throw new InvalidDataException("BPM 请填写 40–240，或填写 0 自动分析。");
            SongEntry song = library.Songs[selectedSong];
            LoadedSong candidate = await library.LoadAsync(song, lifetime.Token);
            try
            {
                Difficulty difficulty = (Difficulty)settings.difficulty;
                double? manual = bpmOverride == 0 ? (double?)null : bpmOverride;
                var result = await beatPreparation.CreateAsync(song, candidate, difficulty, manual, settings.beatSource == 0,
                    forceBeatAnalysis, lifetime.Token);
                Chart next = result.chart;
                if (closing) return;
                next.Validate();
                string directory = StoragePaths.SafeSongDirectory(song.id);
                AtomicFile.Write(Path.Combine(directory, "chart-" + difficulty + ".json"), DataJson.ChartToJson(next));
                audioOutput.Stop();
                audioOutput.clip = candidate.Clip;
                loaded?.Dispose();
                loaded = candidate;
                candidate = null;
                chart = next;
                chartSource = result.source;
                preparedSong = song;
            }
            finally { candidate?.Dispose(); }
        }

        async void SelectSong(int index)
        {
            if (!Idle || library == null || index < 0 || index >= library.Songs.Count || (index == selectedSong && Ready)) return;
            selectedSong = index;
            ResetBpm();
            await RunBusy("正在分析音乐…", PrepareSong);
        }

        async void ChangeDifficulty(int difficulty)
        {
            if (!Idle || library == null || difficulty < 0 || difficulty > 2 || (settings.difficulty == difficulty && Ready)) return;
            settings.difficulty = difficulty;
            await RunBusy("正在生成谱面…", PrepareSong);
        }

        void ResetBpm()
        {
            bpmOverride = 0;
            view.SetBpm(0);
        }

        void RefreshSongs()
        {
            songs = library.Songs.Select(song => new PulseLinkSongView
            {
                Title = song.title, Duration = song.duration, Imported = !song.BuiltIn, Favorite = settings.favorites.Contains(song.id),
                Artwork = song.BuiltIn ? song.title.ToLowerInvariant().Replace(' ', '-') : ""
            }).ToArray();
        }

        public async void Dispatch(string action)
        {
            if (view == null || closing) return;
            try
            {
                if (action.StartsWith("ChoosePhone:", StringComparison.Ordinal) && Idle && overlay == "DeviceSelectPanel")
                {
                    PlayerSlot slot = action.EndsWith("2", StringComparison.Ordinal) ? PlayerSlot.Two : PlayerSlot.One;
                    if (GetPhone(slot).Status.Connected) OpenSelection(new[] { slot });
                }
                else if (overlay == "ConnectionPanel" && (action == "HabitTrain:1" || action == "HabitTrain:2"))
                {
                    RefreshPhones();
                    StartHabitTraining(GetPhone(action.EndsWith("2", StringComparison.Ordinal) ? PlayerSlot.Two : PlayerSlot.One));
                }
                else if (overlay == "ConnectionPanel" && (action == "HabitMode:1" || action == "HabitMode:2"))
                {
                    RefreshPhones();
                    Phone phone = GetPhone(action.EndsWith("2", StringComparison.Ordinal) ? PlayerSlot.Two : PlayerSlot.One);
                    if (CanTrainHabit(phone) && HabitFor(phone) is HabitPreference profile)
                    {
                        profile.Enabled = !profile.Enabled;
                        UpdateHabitProfile(phone);
                    }
                }
                else if (action.StartsWith("Calibrate:", StringComparison.Ordinal) && (SettingsAvailable || State == PlayState.Finished))
                {
                    PlayerSlot slot = action.EndsWith("2", StringComparison.Ordinal) ? PlayerSlot.Two : PlayerSlot.One;
                    GetPhone(slot).Motion.BeginCalibration();
                }
                else if (action.StartsWith("Favorite:", StringComparison.Ordinal) && Idle)
                    ToggleFavorite(int.Parse(action.Substring(9)));
                else if (action.StartsWith("Delete:", StringComparison.Ordinal) && Idle)
                {
                    int index = int.Parse(action.Substring(7));
                    if (library != null && index >= 0 && index < library.Songs.Count && !library.Songs[index].BuiltIn)
                    {
                        pendingDeletion = library.Songs[index];
                        ShowOverlay("DeletePanel");
                    }
                }
                else
                {
                    switch (action)
                    {
                        case "UseKeyboard": if (Idle || needsInput) ChooseInput(true); break;
                        case "UsePhone": if (Idle || needsInput) ChooseInput(false); break;
                        case "Input": if (Idle) ShowOverlay("InputPanel"); break;
                        case "Tutorial": if (SettingsAvailable) OpenTutorial(); break;
                        case "TutorialConnection":
                            if (overlay == "TutorialPanel" && State == PlayState.Lobby)
                            {
                                connectingFromTutorial = true;
                                ShowOverlay("ConnectionPanel");
                            }
                            break;
                        case "DoneTutorial": if (overlay == "TutorialPanel") FinishTutorial(); break;
                        case "Home": case "Back":
                            if (!busy && (State == PlayState.Lobby || State == PlayState.Paused || State == PlayState.Finished)) BackToLobby();
                            break;
                        case "Library":
                            if (!Idle || needsInput) return;
                            selectingSong = false;
                            ShowOverlay("");
                            view.Navigate("Library");
                            break;
                        case "Settings": if (SettingsAvailable && !needsInput) OpenChildPanel("SettingsPanel"); break;
                        case "Credits": if (overlay == "SettingsPanel") ShowOverlay("CreditsPanel"); break;
                        case "Connection":
                            if (SettingsAvailable || State == PlayState.Finished) OpenChildPanel("ConnectionPanel");
                            break;
                        case "CopyPin": if (server != null) GUIUtility.systemCopyBuffer = StoragePaths.VerificationMode ? "038271" : server.Pin; break;
                        case "CloseOverlay": CloseOverlay(); break;
                        case "HabitCancel": if (overlay == "HabitCalibrationPanel") EndHabitTraining(); break;
                        case "HabitRetry":
                            if (overlay == "HabitCalibrationPanel" && habitPhone != null)
                            {
                                RefreshPhones();
                                if (CanTrainHabit(habitPhone) && habitPhone.Status.DeviceId == habitDeviceId)
                                { habitTraining = new MotionRecognizer.HabitTraining(); habitInterrupted = false; }
                            }
                            break;
                        case "HabitDone":
                            if (overlay == "HabitCalibrationPanel" && habitPhone != null)
                            {
                                RefreshPhones();
                                if (!habitInterrupted && CanTrainHabit(habitPhone) && habitPhone.Status.DeviceId == habitDeviceId && habitTraining?.Profile != null)
                                {
                                    habitByDevice[habitDeviceId] = new HabitPreference { Profile = habitTraining.Profile, Enabled = true };
                                    UpdateHabitProfile(habitPhone);
                                    EndHabitTraining();
                                }
                            }
                            break;
                        case "CancelCalibration": CancelCalibration(); break;
                        case "Single": if (Idle && Ready) ChooseSinglePlayer(); break;
                        case "Dual":
                            if (Idle && Ready && !settings.keyboard && phones.All(phone => phone.Status.Connected)) OpenSelection(BothPhones);
                            break;
                        case "Start": if (Idle && selectingSong && Ready) PrepareRound(); break;
                        case "Pause": TogglePause(); break;
                        case "Restart": if (State == PlayState.Paused || State == PlayState.Finished) PrepareRound(); break;
                        case "Shop":
                            if (Idle)
                            {
                                view.SetShopMessage(ReservedModules.Open("Shop").Message);
                                ShowOverlay("ShopPanel");
                            }
                            break;
                        case "Exit": if (Idle) Application.Quit(); break;
                        case "Diagnostics": if (SettingsAvailable) ExportDiagnostics(); break;
                        case "Regenerate": if (Idle && library != null) await RunBusy("正在重新生成谱面…", () => PrepareSong(true)); break;
                        case "Random":
                            if (!Idle || library == null || library.Songs.Count == 0) return;
                            int next = UnityEngine.Random.Range(0, library.Songs.Count);
                            if (library.Songs.Count > 1 && next == selectedSong) next = (next + 1) % library.Songs.Count;
                            SelectSong(next);
                            break;
                        case "Import": if (Idle && library != null) await ImportSong(); break;
                        case "ConfirmDelete": if (Idle && pendingDeletion != null && overlay == "DeletePanel") await RemoveSong(); break;
                    }
                }
                RenderView();
            }
            catch (Exception exception)
            {
                ReportError(exception);
                RenderView();
            }
        }

        void ChooseInput(bool keyboard)
        {
            settings.keyboard = keyboard;
            foreach (Phone phone in phones) UpdateHabitProfile(phone);
            needsInput = false;
            selectedPhones = NoPhones;
            selectingSong = false;
            view.Navigate("Home");
            tutorialMask = 0;
            returnOverlay = "";
            ShowOverlay("TutorialPanel");
            SaveSettings();
        }

        void OpenTutorial()
        {
            tutorialMask = 0;
            returnOverlay = overlay == "SettingsPanel" ? "SettingsPanel" : "";
            ShowOverlay("TutorialPanel");
        }

        void FinishTutorial()
        {
            if (returnOverlay == "SettingsPanel")
            {
                returnOverlay = "";
                ShowOverlay("SettingsPanel");
            }
            else if (!settings.keyboard && !phones.Any(phone => phone.Status.Connected))
                ShowOverlay("ConnectionPanel");
            else ShowOverlay(State == PlayState.Paused ? "PausePanel" : "");
        }

        void OpenChildPanel(string name)
        {
            if (overlay == name) return;
            if (overlay == "CalibrationPanel") returnOverlay = "CalibrationPanel";
            ShowOverlay(name);
        }

        void CloseOverlay()
        {
            switch (overlay)
            {
                case "InputPanel": if (!needsInput) ShowOverlay(""); break;
                case "TutorialPanel": FinishTutorial(); break;
                case "CalibrationPanel": CancelCalibration(); break;
                case "HabitCalibrationPanel": EndHabitTraining(); break;
                case "CreditsPanel": ShowOverlay("SettingsPanel"); break;
                case "PausePanel": TogglePause(); break;
                case "CountdownPanel": break;
                case "ConnectionPanel" when connectingFromTutorial:
                    connectingFromTutorial = false;
                    ShowOverlay("TutorialPanel");
                    break;
                default:
                    pendingDeletion = null;
                    string previous = returnOverlay;
                    returnOverlay = "";
                    ShowOverlay(previous == "CalibrationPanel" && calibratingRound ? previous : State == PlayState.Paused ? "PausePanel" : "");
                    break;
            }
        }

        void ShowOverlay(string panelName)
        {
            if (overlay == "HabitCalibrationPanel" && panelName != overlay && habitTraining != null)
                ClearHabitTraining();
            overlay = panelName;
            view.SetOverlay(panelName);
            if (panelName == "ConnectionPanel") RefreshPairingEndpoints();
        }

        void ChooseSinglePlayer()
        {
            if (settings.keyboard) { OpenSelection(NoPhones); return; }
            PlayerSlot[] connected = phones.Where(phone => phone.Status.Connected).Select(phone => phone.Slot).ToArray();
            if (connected.Length == 1) OpenSelection(connected);
            if (connected.Length == 2) ShowOverlay("DeviceSelectPanel");
        }

        void OpenSelection(PlayerSlot[] slots)
        {
            selectedPhones = slots;
            selectingSong = true;
            ShowOverlay("");
            view.Navigate("SelectSong");
            notice = "";
        }

        async Task ImportSong()
        {
            string file = WindowsFileDialog.OpenAudio();
            if (!string.IsNullOrEmpty(file)) await ImportSongFromFile(file);
        }

        async Task ImportSongFromFile(string file)
        {
            await RunBusy("正在导入音乐并分析节拍…", async () =>
            {
                SongEntry song = await library.ImportAsync(file, lifetime.Token);
                selectedSong = library.Songs.ToList().IndexOf(song);
                ResetBpm();
                RefreshSongs();
                await PrepareSong();
            }, "音乐已导入曲库。");
        }

        async Task RemoveSong()
        {
            SongEntry song = pendingDeletion;
            pendingDeletion = null;
            ShowOverlay("");
            SongEntry previous = library.Songs[selectedSong];
            library.RemoveImported(song);
            settings.favorites = settings.favorites.Where(id => id != song.id).ToArray();
            RefreshSongs();
            if (previous == song)
            {
                selectedSong = 0;
                ResetBpm();
                await RunBusy("正在准备曲目…", PrepareSong, "已从曲库移除。");
            }
            else
            {
                selectedSong = library.Songs.ToList().IndexOf(previous);
                notice = "已从曲库移除。";
            }
            SaveSettings();
        }

        void ToggleFavorite(int index)
        {
            if (library == null || index < 0 || index >= library.Songs.Count) return;
            string id = library.Songs[index].id;
            settings.favorites = settings.favorites.Contains(id)
                ? settings.favorites.Where(value => value != id).ToArray()
                : settings.favorites.Append(id).ToArray();
            SaveSettings();
            RefreshSongs();
        }

        void ChangeSetting(string setting, int value)
        {
            if (!SettingsAvailable) return;
            switch (setting)
            {
                case "MenuVolume": settings.menuVolume = value; break;
                case "GameVolume": settings.gameVolume = value; break;
                case "EffectsVolume": settings.effectsVolume = value; break;
                case "Vibration": settings.vibration = value; break;
                case "Offset": settings.offset = value; break;
                case "Sensitivity":
                    settings.sensitivity = value;
                    foreach (Phone phone in phones) phone.Motion.Sensitivity = value / 100d;
                    break;
                case "FrameRate": settings.frameRate = value; Application.targetFrameRate = FrameRates[value]; break;
                case "Display": settings.displayMode = value; ApplyResolution(); break;
                case "Resolution":
                    resolutionIndex = value;
                    settings.width = resolutions[value].x;
                    settings.height = resolutions[value].y;
                    ApplyResolution();
                    break;
                case "BeatSource":
                    if (Idle)
                    {
                        settings.beatSource = value == 1 ? 1 : 0;
                        SaveSettings();
                    }
                    return;
                case "Bpm": if (Idle) bpmOverride = value; return;
            }
            ApplyVolume();
        }

        bool CanTrainHabit(Phone phone) => Idle && !needsInput && !settings.keyboard && !calibratingRound &&
            phone.Status.Connected && !string.IsNullOrEmpty(phone.Status.DeviceId);

        HabitPreference HabitFor(Phone phone) => phone.Status.Connected && !string.IsNullOrEmpty(phone.Status.DeviceId) &&
            habitByDevice.TryGetValue(phone.Status.DeviceId, out HabitPreference preference) ? preference : null;

        void UpdateHabitProfile(Phone phone)
        {
            HabitPreference preference = settings.keyboard ? null : HabitFor(phone);
            phone.Motion.SetHabitProfile(preference?.Enabled == true ? preference.Profile : null);
        }

        void StartHabitTraining(Phone phone)
        {
            if (!CanTrainHabit(phone)) return;
            habitPhone = phone;
            habitDeviceId = phone.Status.DeviceId;
            habitReturnOverlay = overlay;
            habitInterrupted = false;
            habitTraining = new MotionRecognizer.HabitTraining();
            ShowOverlay("HabitCalibrationPanel");
        }

        void EndHabitTraining() => ShowOverlay(habitReturnOverlay ?? "");

        void ClearHabitTraining()
        {
            habitTraining = null;
            habitPhone = null;
            habitDeviceId = habitReturnOverlay = null;
            habitInterrupted = false;
        }

        PulseLinkHabitView HabitView()
        {
            if (habitTraining == null || habitPhone == null) return null;
            bool sameDevice = CanTrainHabit(habitPhone) && habitPhone.Status.DeviceId == habitDeviceId;
            var step = habitInterrupted ? MotionRecognizer.HabitStep.Retry : habitTraining.Step;
            return new PulseLinkHabitView
            {
                Device = $"手机 {(int)habitPhone.Slot}", Step = step, Direction = habitTraining.Direction,
                Issue = habitInterrupted ? MotionRecognizer.HabitIssue.Interrupted : habitTraining.Issue,
                Accepted = habitTraining.AcceptedInDirection,
                Progress = (float)(step == MotionRecognizer.HabitStep.Baseline ? habitTraining.BaselineProgress : habitTraining.Progress),
                CanRetry = step == MotionRecognizer.HabitStep.Retry && sameDevice,
                CanApply = step == MotionRecognizer.HabitStep.Ready && sameDevice
            };
        }

        void PrepareRound()
        {
            if (chart == null || loaded == null || (State == PlayState.Lobby && !Ready)) return;
            RefreshPhones();
            if (selectedPhones.Length != 0 && (!AllConnected || server == null || !server.ReserveRound(selectedPhones)))
            {
                pauseReason = "请连接本局使用的手机。";
                notice = pauseReason;
                OpenChildPanel("ConnectionPanel");
                return;
            }
            if (selectedPhones.Length == 0) { StartRound(); return; }
            // Every phone round starts with an upright baseline for the selected device or pair.
            calibratingRound = true;
            foreach (PlayerSlot slot in selectedPhones) GetPhone(slot).Motion.BeginCalibration();
            pauseReason = "正在等待手机保持静止…";
            ShowOverlay("CalibrationPanel");
        }

        void CancelCalibration()
        {
            calibratingRound = false;
            returnOverlay = "";
            if (State != PlayState.Paused) server?.ReleaseRound();
            ShowOverlay(State == PlayState.Paused ? "PausePanel" : "");
        }

        void StartRound()
        {
            calibratingRound = false;
            returnOverlay = "";
            if (selectedPhones.Length == 2 && stages[1] == null) stages[1] = CreateStage(1);
            players = selectedPhones.Length == 0
                ? new[] { new RoundPlayer(null, chart) }
                : selectedPhones.Select(slot => new RoundPlayer(slot, chart)).ToArray();
            for (int i = 0; i < players.Length; i++) gameFrames[i] = players[i].Frame;
            roundOffsetMs = settings.offset;
            audioOutput.Stop();
            audioOutput.timeSamples = 0;
            if (menuAudio.isPlaying) menuAudio.Pause();
            effects.Stop();
            lastMissSoundAt = -100;
            songTime = 0;
            resumeAudio = false;
            pauseReason = "";
            BeginCountdown();
        }

        void BeginCountdown()
        {
            State = PlayState.Countdown;
            countdownEnd = SensorServer.Now + CountdownSeconds;
            ShowOverlay("CountdownPanel");
            RenderView();
        }

        void TogglePause()
        {
            if (State == PlayState.Playing || State == PlayState.Countdown)
            {
                PauseRound("已暂停。");
                return;
            }
            if (State != PlayState.Paused || overlay != "PausePanel") return;
            RefreshPhones();
            if (!AllCalibrated)
            {
                pauseReason = PhoneReadiness();
                return;
            }
            roundOffsetMs = settings.offset;
            BeginCountdown();
        }

        void PauseRound(string reason)
        {
            if (State == PlayState.Playing)
            {
                songTime = Math.Max(songTime, AudioTime);
                audioOutput.Pause();
                resumeAudio = true;
            }
            effects.Stop();
            State = PlayState.Paused;
            pauseReason = reason;
            ShowOverlay("PausePanel");
            RenderView();
        }

        void BackToLobby()
        {
            audioOutput.Stop();
            effects.Stop();
            if (!menuAudio.isPlaying && menuAudio.clip != null && !StoragePaths.VerificationMode) menuAudio.Play();
            server?.ReleaseRound();
            State = PlayState.Lobby;
            players = Array.Empty<RoundPlayer>();
            selectedPhones = NoPhones;
            calibratingRound = selectingSong = connectingFromTutorial = resumeAudio = false;
            songTime = 0;
            returnOverlay = notice = pauseReason = "";
            view.Navigate("Home");
            ShowOverlay(needsInput ? "InputPanel" : "");
        }

        void Update()
        {
            if (view == null || settings == null || closing) return;
            double now = SensorServer.Now;
            RefreshPhones();
            if ((State == PlayState.Playing || State == PlayState.Countdown) && !AllCalibrated)
                PauseRound(PhoneReadiness());
            if (State == PlayState.Paused && selectedPhones.Length != 0 && !AllCalibrated && !calibratingRound)
                pauseReason = PhoneReadiness();

            if (State == PlayState.Countdown && now >= countdownEnd)
            {
                if (resumeAudio) audioOutput.UnPause();
                else audioOutput.Play();
                State = PlayState.Playing;
                acceptAfter = now;
                ShowOverlay("");
                RenderView();
            }
            if (State == PlayState.Playing) songTime = Math.Max(songTime, AudioTime);
            FeedPhones(now);
            ReadKeys(now);

            if (calibratingRound)
            {
                pauseReason = PhoneReadiness();
                if (AllCalibrated && overlay == "CalibrationPanel") StartRound();
            }
            if (State == PlayState.Playing)
            {
                foreach (RoundPlayer player in players)
                {
                    bool breaksCombo = player.Judge.Combo > 0;
                    foreach (HitResult missed in player.Judge.Advance(songTime - roundOffsetMs / 1000d))
                    {
                        MarkHit(player, missed, breaksCombo);
                        if (breaksCombo && now - lastMissSoundAt >= .25 && effects.volume > 0)
                        {
                            effects.PlayOneShot(missSound, .28f);
                            lastMissSoundAt = now;
                        }
                        breaksCombo = false;
                    }
                }
                if (songTime >= chart.Duration - .025 || (!audioOutput.isPlaying && songTime > .1)) FinishRound();
            }
            UpdateStages(now);
            if (now - lastRender >= .10) RenderView();
        }

        void RefreshPhones()
        {
            if (server == null) return;
            foreach (Phone phone in phones)
            {
                ServerStatus snapshot = server.Snapshot(phone.Slot);
                bool changed = snapshot.Revision != phone.Status.Revision || snapshot.Connected != phone.Status.Connected ||
                    snapshot.DeviceId != phone.Status.DeviceId;
                phone.Status = snapshot;
                if (!changed) continue;
                if (phone == habitPhone) habitInterrupted = true;
                UpdateHabitProfile(phone);
                phone.Motion.BeginCalibration();
            }
        }

        void FeedPhones(double now)
        {
            while (frames.TryDequeue(out SensorFrame frame))
            {
                Phone phone = GetPhone(frame.Player);
                if (!phone.Status.Connected || frame.ConnectionRevision != phone.Status.Revision) continue;
                trace.Enqueue(frame);
                while (trace.Count > 500) trace.Dequeue();
                GestureEvent gesture = phone.Motion.Feed(frame);
                if (overlay == "HabitCalibrationPanel")
                {
                    if (phone == habitPhone && !habitInterrupted) habitTraining?.Feed(frame);
                    continue;
                }
                if (gesture == null || settings.keyboard) continue;
                if (overlay == "TutorialPanel") tutorialMask |= 1 << (int)gesture.Gesture;
                if (State != PlayState.Playing || gesture.ServerTime < acceptAfter) continue;
                foreach (RoundPlayer player in players)
                {
                    if (player.Slot != frame.Player) continue;
                    double gestureTime = songTime - Math.Max(0, now - gesture.ServerTime);
                    Hit(player, gesture.Gesture, gestureTime, now);
                }
            }
        }

        void ReadKeys(double now)
        {
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (!string.IsNullOrEmpty(overlay) && overlay != "CountdownPanel") CloseOverlay();
                else TogglePause();
                RenderView();
            }
            if (!settings.keyboard || (State != PlayState.Playing && overlay != "TutorialPanel")) return;
            if (Input.GetKeyDown(KeyCode.S) || Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.Space)) KeyboardGesture(Gesture.SwipeDown, now);
            if (Input.GetKeyDown(KeyCode.A) || Input.GetKeyDown(KeyCode.LeftArrow)) KeyboardGesture(Gesture.SwipeLeft, now);
            if (Input.GetKeyDown(KeyCode.D) || Input.GetKeyDown(KeyCode.RightArrow)) KeyboardGesture(Gesture.SwipeRight, now);
            if (Input.GetKeyDown(KeyCode.W) || Input.GetKeyDown(KeyCode.UpArrow)) KeyboardGesture(Gesture.SwipeUp, now);
        }

        void KeyboardGesture(Gesture gesture, double now)
        {
            if (overlay == "TutorialPanel") tutorialMask |= 1 << (int)gesture;
            else if (State == PlayState.Playing) Hit(players[0], gesture, songTime, now);
        }

        void Hit(RoundPlayer player, Gesture gesture, double time, double now)
        {
            HitResult hit = player.Judge.Hit(gesture, time - roundOffsetMs / 1000d);
            if (hit == null) return;
            MarkHit(player, hit);
            if (effects.volume > 0)
            {
                float gain = hit.Grade == Grade.Good ? .78f : 1f;
                effects.PlayOneShot(hitSound, gain * (generatedHit == null ? .60f : 1f));
                if (hit.Grade == Grade.Perfect) effects.PlayOneShot(perfectAccent, .34f);
            }
            if (player.Slot.HasValue) server?.Vibrate(player.Slot.Value, settings.vibration);
        }

        void MarkHit(RoundPlayer player, HitResult hit, bool brokeCombo = false)
        {
            PulseLinkNoteView note = player.Frame.Notes[hit.Index];
            note.Resolved = true;
            note.Hit = hit.Grade != Grade.Miss;
            player.Frame.LastHit = hit.Grade.ToString().ToUpperInvariant();
            player.LastHitAt = songTime;
            if (State == PlayState.Playing)
                player.Frame.Impacts.Add(new PulseLinkImpact(hit.Index, hit.Grade, note.Hit ? player.Judge.Combo : 0, brokeCombo));
        }

        void UpdateStages(double now)
        {
            bool visible = RoundActive;
            for (int i = 0; i < stages.Length; i++)
            {
                RhythmStage3D stage = stages[i];
                if (stage == null) continue;
                bool active = visible && i < players.Length;
                stage.SetVisible(active);
                if (!active) continue;
                Rect bounds = view.StageViewport(i).worldBound;
                float scale = Root.worldBound.width > 0 ? Screen.width / Root.worldBound.width : 1;
                if (bounds.width > 1 && bounds.height > 1)
                {
                    RenderTexture previous = stage.Output;
                    stage.Resize(Mathf.RoundToInt(bounds.width * scale), Mathf.RoundToInt(bounds.height * scale));
                    if (previous != stage.Output) view.SetStageTexture(i, stage.Output);
                }
                PulseLinkGameFrame frame = players[i].Frame;
                frame.SongTime = songTime;
                frame.JudgmentTime = songTime - roundOffsetMs / 1000d;
                frame.Flash = Math.Max(0, 1 - (songTime - players[i].LastHitAt) / .40);
                stage.SetFrame(frame);
                view.TickStageImpact(i, frame);
                frame.Impacts.Clear();
            }
            if (visible)
                view.TickGame(gameFrames, players.Length, chart.Duration, Math.Max(1, (int)Math.Ceiling(countdownEnd - now)));
        }

        void FinishRound()
        {
            if (State != PlayState.Playing) return;
            State = PlayState.Finished;
            audioOutput.Stop();
            server?.ReleaseRound();
            foreach (RoundPlayer player in players)
                foreach (HitResult missed in player.Judge.Advance(chart.Duration + 1))
                    MarkHit(player, missed);
            string at = DateTimeOffset.Now.ToString("o");
            string roundId = Guid.NewGuid().ToString("N");
            string lines = string.Join(Environment.NewLine, players.Select(player =>
            {
                Judge judge = player.Judge;
                return JsonUtility.ToJson(new SavedResult
                {
                    at = at, title = chart.Title, difficulty = chart.Difficulty.ToString(), engine = "Unity",
                    input = player.Slot.HasValue ? "phone" : "keyboard-test",
                    roundId = roundId, playerCount = players.Length, playerSlot = (int)(player.Slot ?? PlayerSlot.One),
                    score = judge.Score, maxCombo = judge.MaxCombo, accuracy = judge.Accuracy, perfect = judge.Counts[0],
                    great = judge.Counts[1], good = judge.Counts[2], miss = judge.Counts[3], bpm = chart.Bpm,
                    offsetMs = roundOffsetMs, sensitivity = settings.sensitivity
                });
            }));
            try
            {
                File.AppendAllText(Path.Combine(StoragePaths.DataRoot, "results.jsonl"), lines + Environment.NewLine);
                notice = "成绩已保存。";
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                notice = "成绩保存失败：" + exception.Message;
            }
            ShowOverlay("");
            RenderView();
        }

        string PhoneReadiness()
        {
            var waiting = selectedPhones.Where(slot => !GetPhone(slot).Status.Connected).Select(slot => $"{(int)slot} 号手机");
            string absent = string.Join("、", waiting);
            if (absent.Length > 0) return absent + "已掉线。重新连接并校准后可继续。";
            return string.Join("　", selectedPhones.Select(slot =>
            {
                Phone phone = GetPhone(slot);
                return $"{(int)slot} 号手机  " + (phone.Ready ? "已校准" : $"{phone.Motion.CalibrationProgress:P0}");
            }));
        }

        void RenderView()
        {
            if (view == null || settings == null) return;
            lastRender = SensorServer.Now;
            if (overlay == "ConnectionPanel" && lastRender >= nextPairingRefresh) RefreshPairingEndpoints();
            int count = phones.Count(phone => phone.Status.Connected);
            bool ready = Ready;
            string unavailable = server == null ? "手机连接端口不可用" : "等待手机连接";
            string hint = settings.keyboard ? "键盘模式 · 单人可用，无需手机" : count == 0 ? unavailable :
                count == 1 ? "手机体感 · 已连接 1 台，可单人演奏" : "手机体感 · 已连接 2 台，可单人或双人演奏";
            if (State == PlayState.Paused && selectedPhones.Length != 0 && AllCalibrated && !calibratingRound &&
                pauseReason != "已暂停。")
                pauseReason = "设备已就绪，点击继续演奏。";
            view.Render(new PulseLinkUiState
            {
                State = State, Songs = songs, SelectedSong = songs.Length == 0 ? -1 : selectedSong,
                KeyboardMode = settings.keyboard, NeedsInput = needsInput, Difficulty = settings.difficulty, Busy = busy, Ready = ready,
                ConnectedCount = count, InputHint = hint, Notice = notice, PauseReason = pauseReason,
                PairingEndpoints = pairingLabels, PairingIndex = pairingIndex, PairingTexture = pairingTexture,
                IP = "电脑 IPv4  " + (pairingIndex < 0 ? "请查看 Windows 网络设置" : pairingEndpoints[pairingIndex].Address.ToString()) +
                    "\nUDP 端口  " + (StoragePaths.VerificationMode ? PairingQr.Port.ToString() : server?.Port.ToString() ?? "—"),
                Pin = server == null ? "—" : string.Join(" ", (StoragePaths.VerificationMode ? "038271" : server.Pin).ToCharArray()),
                Habit = HabitView(),
                Devices = phones.Select(phone =>
                {
                    HabitPreference preference = HabitFor(phone);
                    return new PulseLinkDeviceView
                    {
                        Name = phone.Status.Name, Connected = phone.Status.Connected, Calibrated = phone.Ready, Progress = (float)phone.Motion.CalibrationProgress,
                        CanTrainHabit = CanTrainHabit(phone), HasHabitProfile = preference != null, UseHabitProfile = phone.Motion.Profile != null,
                        Telemetry = phone.Status.Connected ? $"{phone.Status.Name}\n收到 {phone.Status.Received:N0} 帧  ·  丢包 {phone.Status.Missing:N0}\n" +
                            $"倾角 {phone.Motion.AngleDegrees:F0}°  ·  加速度 {phone.Motion.Acceleration:F1} m/s²" : "等待此设备位配对"
                    };
                }).ToArray(),
                CanContinue = State == PlayState.Paused && AllCalibrated && !calibratingRound,
                CanRestart = (State == PlayState.Paused || State == PlayState.Finished) && !calibratingRound,
                ChartInfo = CurrentChartInfo(ready),
                CanPrepareChart = Idle && library != null,
                Setup = selectedPhones.Length == 0 ? "单人模式 · 键盘" :
                    selectedPhones.Length == 2 ? "双人模式 · 两台手机" : "单人模式 · 手机 " + (int)selectedPhones[0],
                RoundTitle = chart?.Title ?? "", TutorialMask = tutorialMask, DeleteTitle = pendingDeletion?.title ?? "",
                Players = players.Select((player, index) => new PulseLinkPlayerView
                {
                    Title = player.Slot.HasValue ? $"{(players.Length == 2 ? $"玩家 {index + 1} · " : "")}手机 {(int)player.Slot.Value}" : "键盘",
                    Score = player.Judge.Score, Combo = player.Judge.Combo, MaxCombo = player.Judge.MaxCombo,
                    Accuracy = player.Judge.Accuracy, Counts = player.Judge.Counts
                }).ToArray()
            });
        }

        string CurrentChartInfo(bool ready)
        {
            if (busy) return "正在准备谱面…";
            if (!ready) return "请选择可用曲目";
            string stats = $"{chart.Bpm:F0} BPM   ·   {chart.Notes.Count} 个音符";
            if (chart.Method == ModelBeatChart.Method) return stats + "\n" + chartSource;
            return stats + "\n" + chartSource + (chartSource.StartsWith("手动", StringComparison.Ordinal) ? "" : $" · {chart.Confidence:P0} 节拍置信度");
        }

        void ExportDiagnostics()
        {
            var value = new DiagnosticSnapshot
            {
                created = DateTimeOffset.Now.ToString("o"), state = State.ToString(), calibrated = AllCalibrated,
                chartJson = chart == null ? null : DataJson.ChartToJson(chart), frames = trace.ToArray()
            };
            string path = Path.Combine(StoragePaths.DataRoot, "diagnostics-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json");
            AtomicFile.Write(path, JsonUtility.ToJson(value, true));
            notice = "诊断已导出：" + path;
        }

        void ReportError(Exception exception)
        {
            Error = exception.Message;
            notice = "操作失败：" + exception.Message;
            Debug.LogWarning(exception);
        }

        void SaveSettings()
        {
            try { settings?.Save(); }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException) { ReportError(exception); }
        }

        void OnApplicationFocus(bool focused)
        {
            if (!focused && view != null && !StoragePaths.VerificationMode && (State == PlayState.Playing || State == PlayState.Countdown))
                PauseRound("窗口失去焦点，已暂停。");
        }

        void OnApplicationPause(bool paused)
        {
            if (paused) OnApplicationFocus(false);
        }

        void OnDestroy()
        {
            if (Instance != this) return;
            closing = true;
            lifetime.Cancel();
            server?.Dispose();
            loaded?.Dispose();
            if (generatedHit != null) Destroy(generatedHit);
            if (perfectAccent != null) Destroy(perfectAccent);
            if (missSound != null) Destroy(missSound);
            view?.ReleaseStageArt();
            SaveSettings();
            if (pairingTexture != null) Destroy(pairingTexture);
            if (panel != null) Destroy(panel);
            lifetime.Dispose();
            Instance = null;
        }

        internal async Task PrepareVerificationSongAsync(double seconds)
        {
            BackToLobby();
            selectedSong = library.Songs.ToList().FindIndex(song => song.title == "Neon Steps");
            AudioClip original = Resources.Load<AudioClip>("Songs/Neon Steps");
            int count = Math.Min(original.samples, (int)(seconds * original.frequency));
            float[] samples = new float[count * original.channels];
            original.GetData(samples, 0);
            var clip = AudioClip.Create("Verification short song", count, original.channels, original.frequency, false);
            clip.SetData(samples, 0);
            var pcm = new PcmAudio { Channels = original.channels, SampleRate = original.frequency, Samples = samples };
            loaded.Dispose();
            loaded = new LoadedSong { Clip = clip, Analysis = pcm.AnalysisSamples(), OwnsClip = true };
            audioOutput.clip = clip;
            chart = await Task.Run(() => BeatAnalyzer.Analyze(loaded.Analysis, 11025, library.Songs[selectedSong].title, (Difficulty)settings.difficulty));
            preparedSong = library.Songs[selectedSong];
            RenderView();
        }

        internal void VerificationSetChart(List<Note> notes)
        {
            if (!StoragePaths.VerificationMode || !settings.keyboard || !Ready || State != PlayState.Lobby)
                throw new InvalidOperationException("Impact fixture requires the ready keyboard verification lobby.");
            chart = new Chart(chart.Title, chart.Duration, chart.Bpm, chart.Confidence, "impact-verification", chart.Difficulty, notes);
            chart.Validate();
        }

        internal Task VerificationImportFromFile(string path)
        {
            if (!StoragePaths.VerificationMode || !Idle) throw new InvalidOperationException("Model import fixture requires the idle verification lobby.");
            return ImportSongFromFile(path);
        }

        internal int VerificationBeatStarts => localBeat.Starts;

        internal void VerificationRoundGesture(int playerIndex, Gesture gesture, double time)
        {
            if (!StoragePaths.VerificationMode || State != PlayState.Playing || playerIndex < 0 || playerIndex >= players.Length) return;
            Hit(players[playerIndex], gesture, time, SensorServer.Now);
        }

        internal void VerificationKeyboardGesture(Gesture gesture, double time)
        {
            if (settings.keyboard && State == PlayState.Playing) Hit(players[0], gesture, time, SensorServer.Now);
        }
    }

    [Serializable] public sealed class SavedResult
    {
        public string at, title, difficulty, input, engine, roundId;
        public int score, maxCombo, perfect, great, good, miss, offsetMs, sensitivity, playerCount, playerSlot;
        public double accuracy, bpm;
    }

    [Serializable] sealed class DiagnosticSnapshot
    {
        public string created, state, chartJson;
        public bool calibrated;
        public SensorFrame[] frames;
    }
}
