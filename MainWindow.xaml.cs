using System;
using System.Diagnostics;
using System.Globalization;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Net.Http;
using System.Text.Json;
using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using NAudio.Wave;

namespace AuralDesk
{
    public partial class MainWindow : Window
    {
        private readonly AppSettings settings = AppSettings.Load();
        private bool loaded;
        private bool isPlaying = true;
        private bool hqOn = true;
        private bool hqIsPlaying;
        private bool hqPolling;
        private int hqPrevState = -1;
        private int hqFailCount;
        private DateTime lastHqPoll = DateTime.MinValue;
        private double lastHqPosition = -1;
        private DateTime lastHqMoveTime = DateTime.MinValue;
        // 播放期间最后一次有效的位置/时长：HQPlayer 停止后 Status 里的 position/length 会清零，
        // 只能用这两个残留值判断「是播到结尾停的」还是「用户手动停的」。
        private double hqLastPlayPos;
        private double hqLastPlayLen;
        // 本曲第一次真正进入播放态的时间：起播缓冲阶段 Position 会一直是 0，
        // 不能拿上一首的残留位置判断「播完」，也不能让极短的异常文件立刻触发切歌
        private DateTime hqPlayingSince = DateTime.MinValue;
        private bool hqPlayedThisTrack; // 本曲确实进入过播放态，跨过 2→3→0 的停止过渡
        private DateTime hqPlayRequestTime = DateTime.MinValue;
        private bool hqAwaitStart;   // 已把文件交给 HQPlayer、正在等它真正起播
        private double hqVolume;     // HQPlayer 当前音量（dB）
        private bool hqVolumeEditing;
        private HqPlayerStatus? hqLastStatus;
        private string hqExternalSong = "";
        private HqPlayerState? hqChainState;
        private List<HqListEntry> hqFilters = new();
        private List<HqListEntry> hqShapers = new();
        private List<HqListEntry> hqRates = new();
        private List<HqListEntry> hqModes = new();
        private int hqChainModeSeen = -1;
        private DateTime lastHqChainPoll = DateTime.MinValue;
        private DateTime lastHqRatesPoll = DateTime.MinValue;
        private bool browserHooked;      // WebView2 事件只绑一次
        private bool browserScriptAdded; // 注入脚本只注册一次
        private readonly HqPlayerClient hqPlayer;
        private readonly DispatcherTimer statsTimer;
        private ulong lastIdleTicks;
        private ulong lastKernelTicks;
        private ulong lastUserTicks;
        private bool cpuBaselineReady;
        private bool isFullScreen;
        private WindowState prevWindowState;
        private WindowStyle prevWindowStyle;
        private ResizeMode prevResizeMode;
        private Rect prevBounds;
        private DispatcherTimer? playTimer;
        private TimeSpan playbackPos;
        private double totalDurationSeconds;
        private readonly List<TimeSpan> lyricTimes = new();
        private readonly List<TextBlock> lyricLines = new();
        private readonly List<Color> lyricOriginalColors = new();
        private readonly List<TextBlock> lyricTrans = new();
        private readonly List<Color> lyricTransOriginalColors = new();
        private readonly List<(TimeSpan time, string main, string trans)> lyricEntries = new();
        private int activeLyricIndex = -1;
        private bool lyricFadeReady;
        private readonly SystemAudioPlayer systemPlayer = new();
        private readonly FoobarClient foobar = new();
        private bool fbPolling;
        private bool fbIsPlaying;
        private bool fbHadPlayed;
        private string fbPrevState = "";
        // 播放期间最后一次观测到的位置/时长：beefweb 在播放结束后会把 position/duration 清零，
        // 只能靠这两个残留值判断「是走到结尾停的」还是「用户手动停的」。
        private double fbLastPos;
        private double fbLastDuration;
        // foobar2000 没有可用的播放位置接口（停止后立即清零），进度条改为本地自计时：
        // 播放期间累加，暂停/停止冻结；每次轮询再用播放器回报的位置校准一次。
        private TimeSpan fbClockBase = TimeSpan.Zero;
        private DateTime fbClockStart = DateTime.MinValue;
        private bool fbClockRunning;
        private DateTime lastFbPoll = DateTime.MinValue;
        private DateTime fbPlayRequestTime = DateTime.MinValue;
        private FoobarStatus? fbStatus;
        private int fbFailCount;
        private string foobarActiveOutput = "";
        private DateTime lastFoobarOutputPoll = DateTime.MinValue;
        private readonly RemoteControlServer remoteControl = new();
        private DateTime lastResumeSave = DateTime.MinValue;
        private readonly HttpClient httpClient = new();
        private string? lastCapturedUrl;
        private DateTime lastCapturedTime = DateTime.MinValue;
        private int capturedSongCount;
        private readonly QQMusicDownloader qqDownloader = new();
        private readonly QqApiSidecar qqSidecar = new();
        private readonly QqApiClient qqApi = new("http://127.0.0.1:8123");
        private readonly ObservableCollection<QqSongItem> qqSongs = new();
        private readonly ObservableCollection<QqPlaylistItem> qqPlaylists = new();
        private string qqTab = "fav";
        private bool qqViewEnteredOnce;
        private int qqListGeneration;
        private List<QqSongItem> qqSongsFull = new();
        private readonly ObservableCollection<QqHomeCard> qqHomeCards = new();
        private int qqPage = 1;
        private bool qqHasMore;
        private bool qqLoading;
        private bool qrPolling;
        private bool radarHasMore;
        private bool radarLoading;
        private readonly HashSet<string> qqShownMids = new();
        private List<string> cachedMidsList = new();
        private DateTime cachedMidsTime = DateTime.MinValue;
        private readonly HashSet<string> favMidSet = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> favAlbumMidSet = new(StringComparer.OrdinalIgnoreCase);
        private QqSongItem? qqDownloadingSong;
        private long currentPlaylistId;
        private string currentPlaylistName = "";
        private string currentAlbumMid = "";
        private string currentSingerMid = "";
        private string currentSingerName = "";
        private string currentSingerTab = "songs";
        private string currentSearchTab = "song";
        private string qqBackTarget = "home";
        private bool qqSearchLoading;
        private int qqSingerPage = 1;
        private bool qqSingerHasMore;
        private readonly HashSet<string> qqSingerShownMids = new(StringComparer.OrdinalIgnoreCase);
        private int qqSingerAlbumPage = 1;
        private bool qqSingerAlbumsAllLoaded;
        private bool qqSingerLoading;
        private readonly ObservableCollection<QqAlbumInfo> qqAlbums = new();
        private readonly ObservableCollection<QqAlbumInfo> qqSearchAlbums = new();
        private readonly ObservableCollection<QqSingerInfo> qqSearchSingers = new();
        private readonly ObservableCollection<QqSongItem> qqSearchSongs = new();
        private readonly ObservableCollection<QqSongItem> qqSingerSongs = new();
        private readonly ObservableCollection<QqAlbumInfo> qqSingerAlbums = new();
        private readonly ObservableCollection<QueueTrack> queueTracks = new();
        private readonly List<QqSongInfo> qqSongCache = new();
        private readonly object qqSongLock = new();
        private readonly Dictionary<string, double> qqDownloadProgress = new();
        // 同一时刻对同一首 mid 的播放与预缓存共享一次下载任务，避免并发写冲突和重复请求
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Task<(string File, string QualityName)?>> inflightDownloads = new();
        // 并发下载时多首歌可能同时取同一张专辑封面，用线程安全字典
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte[]?> coverBytesCache = new();
        /// <summary>主页推荐卡片。</summary>
        public sealed class QqHomeCard
        {
            public required string Title { get; init; }
            public string CoverUrl { get; init; } = "";
            public string Sub { get; init; } = "";
            public string Icon { get; init; } = "";
            public string Type { get; init; } = "";   // songlist / newsong
            public string TargetId { get; init; } = "";
        }

        private sealed class QqSongInfo
        {
            public string Songmid { get; set; } = "";
            public string Songname { get; set; } = "";
            public string Singer { get; set; } = "";
        }

        private static string QqInjectScript
        {
            get
            {
                try
                {
                    var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "qq_inject.js");
                    return File.Exists(path) ? File.ReadAllText(path) : "";
                }
                catch
                {
                    return "";
                }
            }
        }
        private bool scrollAnimating;
        private double scrollStart;
        private double scrollDelta;
        private DateTime scrollStartTime;
        private Border? topSpacer;
        private Border? bottomSpacer;
        private const double MainFont = 15;
        private const double MainFontActive = 18;
        private const double TransFont = 12.5;
        private const double TransFontActive = 14;

        public MainWindow()
        {
            InitializeComponent();
            // 版本号直接取程序集版本，不再写死在资源里（以前一直显示「v0.1.0 · 界面原型」）
            var ver = typeof(MainWindow).Assembly.GetName().Version;
            if (ver != null)
                AppFooterView.Text = $"v{ver.Major}.{ver.Minor}.{ver.Build}";
            hqPlayer = new HqPlayerClient(
                string.IsNullOrWhiteSpace(settings.HqAddress) ? "127.0.0.1" : settings.HqAddress.Trim(),
                NormalizeHqPort(settings.HqPort));
            foobar.UpdateEndpoint("127.0.0.1",
                settings.FoobarPort > 0 ? settings.FoobarPort : FoobarClient.DefaultPort);
            QueueList.ItemsSource = queueTracks;
            ShowView("stream");
            ApplySettings();
            loaded = true;
            // 启动时立即按保存的输出方式渲染卡片，避免先闪一下 HQPlayer 默认样式
            UpdateChainCard();
            ApplyRemoteControl();
            Loaded += (_, _) => Dispatcher.BeginInvoke(new Action(CheckForUpdatesOnStart));
            statsTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            statsTimer.Tick += UpdateStats;
            statsTimer.Start();
            InitLyrics();
            systemPlayer.PlaybackStopped += () => Dispatcher.BeginInvoke(new Action(async () =>
            {
                // 切歌/手动停止时 Stop() 也会触发本事件。除了起播时间窗，还要看播放头
                // 是否真的走到结尾——否则换输出设备、点暂停后关闭文件都会把队列往前顶。
                if ((DateTime.UtcNow - lastPlayStart).TotalMilliseconds < 800) return;
                SyncPlayIcon();
                if (!systemPlayer.HasFile) return;
                double length = 0, position = 0;
                try
                {
                    length = systemPlayer.Length.TotalSeconds;
                    position = systemPlayer.Position.TotalSeconds;
                }
                catch
                {
                    return;
                }
                if (length <= 1)
                {
                    // 读不出时长的文件通常是坏文件/解码器不支持，按失败计数而不是无限切歌
                    await SkipBrokenTrackAsync("系统输出曲目时长未知");
                    return;
                }
                if (position < length - 1.5) return;
                await PlayNextQueueAsync(completed: true, automatic: true);
            }));
            SetPlaying(false);
            RestoreQueue();
            SetHqConnected(false);
            _ = TryConnectHqAsync();
            Loaded += OnFirstLoaded;
            QqHomeList.ItemsSource = qqHomeCards;
            QqSongList.ItemsSource = qqSongs;
            QqPlaylistList.ItemsSource = qqPlaylists;
            QqAlbumList.ItemsSource = qqAlbums;
            QqSearchSongList.ItemsSource = qqSearchSongs;
            QqSearchAlbumList.ItemsSource = qqSearchAlbums;
            QqSearchSingerList.ItemsSource = qqSearchSingers;
            QqSingerSongList.ItemsSource = qqSingerSongs;
            QqSingerAlbumList.ItemsSource = qqSingerAlbums;
            if (qqApi.LoadSavedCredential())
                _ = RestoreLoginStateAsync();
        }

        private void OnFirstLoaded(object? sender, RoutedEventArgs e)
        {
            Loaded -= OnFirstLoaded;
            // 等主界面稳定后再检测 HQPlayer，未安装则提醒一次
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                TryAutoStartHqPlayer();
                // 带 --show-hq-dialog 启动参数可强制预览弹窗（调试/效果确认用）
                var forcePreview = Environment.GetCommandLineArgs()
                    .Contains("--show-hq-dialog", StringComparer.OrdinalIgnoreCase);
                if (!forcePreview && (HqInstallationDetector.IsInstalled() || settings.HqMissingShown))
                    return;
                var dlg = new HqMissingDialog { Owner = this };
                dlg.ShowDialog();
                // 正式提醒只弹一次；--show-hq-dialog 预览不写标记，方便反复查看效果
                if (!forcePreview)
                {
                    settings.HqMissingShown = true;
                    SaveSettings();
                }
            }));
        }

        /// <summary>设置开启时，若 HQPlayer 未在运行则按自选路径（或常见路径）拉起。</summary>
        private void TryAutoStartHqPlayer()
        {
            try
            {
                if (!settings.AutoStartHqPlayer)
                    return;
                if (IsHqPlayerRunning())
                    return;
                var exe = ResolveHqPlayerExe();
                if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
                    return;
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
                LogQqDebug("已自动启动 HQPlayer: " + exe);
            }
            catch (Exception ex)
            {
                LogQqDebug("自动启动 HQPlayer 失败: " + ex.Message);
            }
        }

        private static bool IsHqPlayerRunning()
        {
            foreach (var name in new[] { "HQPlayer6Desktop", "HQPlayer5Desktop", "HQPlayer" })
            {
                if (Process.GetProcessesByName(name).Length > 0)
                    return true;
            }
            return false;
        }

        private string? ResolveHqPlayerExe()
        {
            if (!string.IsNullOrWhiteSpace(settings.HqPlayerExePath) &&
                File.Exists(settings.HqPlayerExePath))
            {
                return settings.HqPlayerExePath.Trim();
            }
            return HqInstallationDetector.LocateExe();
        }

        private static int NormalizeHqPort(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return 4321;
            if (raw.Trim() == "10020") return 4321; // 旧版本默认端口迁移
            return int.TryParse(raw.Trim(), out var n) && n > 0 ? n : 4321;
        }

        private string HqHost =>
            string.IsNullOrWhiteSpace(HqAddressBox?.Text)
                ? settings.HqAddress
                : HqAddressBox.Text.Trim();

        private int HqPort => NormalizeHqPort(HqPortBox?.Text ?? settings.HqPort);

        /// <summary>当前输出是否走 HQPlayer（升频开关打开且输出选择 HQPlayer）。</summary>
        private bool UseHqOutput => hqOn && OutputCombo?.SelectedIndex == 1;

        /// <summary>当前输出是否走 foobar2000（beefweb 插件，由 foobar 负责独占输出）。</summary>
        private bool UseFoobarOutput => OutputCombo?.SelectedIndex == 2;

        private static string FormatRate(long hz)
        {
            if (hz >= 1000000) return (hz / 1000000.0).ToString("0.##") + "MHz";
            if (hz >= 1000) return (hz / 1000.0).ToString("0.#") + "kHz";
            return hz + "Hz";
        }

        private void SetHqConnected(bool connected, long activeRate = 0, string activeMode = "",
            int track = 0, int tracksTotal = 0)
        {
            if (HqStatusDot == null || HqStatusText == null || NaaStatusText == null) return;
            if (connected)
            {
                HqStatusDot.Fill = (Brush)FindResource("OkBrush");
                HqStatusText.Text = activeRate > 0
                    ? "已连接 · 升频 " + HqModeLabel(activeMode) + " " + FormatRate(activeRate)
                    : "已连接 · 升频";
                // HQPlayer 里直接播本地文件时也能看到进度（第几首 / 共几首）
                if (tracksTotal > 0)
                    HqStatusText.Text += $" · {Math.Clamp(track + 1, 1, tracksTotal)}/{tracksTotal}";
                NaaStatusText.Text = Lang.T("HQPlayer · 已连接");
            }
            else
            {
                HqStatusDot.Fill = (Brush)FindResource("TextDimBrush");
                HqStatusText.Text = Lang.T("未连接");
                NaaStatusText.Text = Lang.T("HQPlayer · 未连接");
            }
            // 底部 HQPlayer 芯片只在选择了 HQPlayer 输出时出现
            NaaStatusText.Visibility = UseHqOutput ? Visibility.Visible : Visibility.Collapsed;
        }

        private static string HqModeLabel(string activeMode)
        {
            if (string.IsNullOrEmpty(activeMode)) return "";
            if (activeMode.Contains("DSD", StringComparison.OrdinalIgnoreCase)) return "DSD";
            if (activeMode.Contains("PCM", StringComparison.OrdinalIgnoreCase)) return "PCM";
            if (activeMode.Contains("source", StringComparison.OrdinalIgnoreCase)) return "";
            return activeMode.Trim();
        }

        // ------------------------------------------------------------------
        // HQPlayer 处理链卡片
        // ------------------------------------------------------------------

        private static string HqStateWord(int state) => state switch
        {
            2 => Lang.T("播放中"),
            1 => Lang.T("暂停"),
            3 => Lang.T("停止中"),
            _ => Lang.T("已停止")
        };

        private string HqListName(List<HqListEntry> list, int index)
        {
            foreach (var e in list)
                if (e.Index == index && !string.IsNullOrEmpty(e.Name))
                    return e.Name;
            return "";
        }

        /// <summary>
        /// 把后端/地址/设备拼成一行：段与段之间用 " · "，段内空格换成不换行空格，
        /// 这样 TextWrapping 只会在 "·" 处换行，不会把 "Audalytic DR70" 这类名字劈开。
        /// 太长的段（例如 WASAPI 的 GUID）保留普通空格，允许正常换行。
        /// </summary>
        private static string JoinDetail(params string[] parts)
        {
            var segments = new List<string>();
            foreach (var part in parts)
            {
                if (string.IsNullOrWhiteSpace(part)) continue;
                foreach (var seg in part.Split(" · ",
                             StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    segments.Add(seg.Length <= 26 ? seg.Replace(" ", "\u00A0") : seg);
                }
            }
            // 分隔符写成「空格 + · + 不换行空格」：需要换行时断在 · 前面，
            // 让「· hw:CARD=...」整段落到下一行，而不是把 · 留在行尾。
            return string.Join(" \u00B7\u00A0", segments);
        }

        private sealed class HqChainSnapshot
        {
            public HqPlayerStatus? Status;
            public HqPlayerState? State;
            public List<HqListEntry>? Filters;
            public List<HqListEntry>? Shapers;
            public List<HqListEntry>? Rates;
            public List<HqListEntry>? Modes;
        }

        /// <summary>拉一次 HQPlayer 状态 + 处理链枚举并刷新卡片（后台线程发命令，回到 UI 线程渲染）。</summary>
        private async Task<bool> RefreshHqChainAsync(bool forceLists = false)
        {
            var snap = await Task.Run(() =>
            {
                var status = hqPlayer.GetStatus();
                if (status == null) return new HqChainSnapshot();
                var st = hqPlayer.GetState();
                if (st != null && st.Mode != hqChainModeSeen)
                {
                    hqPlayer.InvalidateLists();
                    hqChainModeSeen = st.Mode;
                }
                var refreshRates = forceLists ||
                    (DateTime.UtcNow - lastHqRatesPoll).TotalSeconds > 2;
                if (refreshRates) lastHqRatesPoll = DateTime.UtcNow;
                return new HqChainSnapshot
                {
                    Status = status,
                    State = st,
                    Filters = hqPlayer.GetList("filters", forceLists),
                    Shapers = hqPlayer.GetList("shapers", forceLists),
                    Rates = hqPlayer.GetList("rates", refreshRates),
                    Modes = hqPlayer.GetList("modes", forceLists)
                };
            });

            if (snap.Status == null)
            {
                hqLastStatus = null;
                hqChainState = null;
                UpdateChainCard();
                return false;
            }
            hqLastStatus = snap.Status;
            hqChainState = snap.State;
            if (snap.Filters != null) hqFilters = snap.Filters;
            if (snap.Shapers != null) hqShapers = snap.Shapers;
            if (snap.Rates != null) hqRates = snap.Rates;
            if (snap.Modes != null) hqModes = snap.Modes;
            UpdateChainCard();
            return true;
        }

        /// <summary>当前音源格式（卡片「源」行）：优先队列歌曲实际解析出的规格。</summary>
        private string CurrentSourceText(HqPlayerStatus? hqStatus = null)
        {
            var cur = currentQueueIndex >= 0 && currentQueueIndex < queueTracks.Count
                ? queueTracks[currentQueueIndex]
                : null;
            var source = cur?.QualityName ?? "";
            var sep = source.LastIndexOf(" · ", StringComparison.Ordinal);
            if (sep >= 0) source = source[(sep + 3)..];
            if (string.IsNullOrEmpty(source)) source = hqStatus?.Song ?? "";
            return string.IsNullOrEmpty(source) ? "—" : source;
        }

        /// <summary>按当前输出方式（HQPlayer / Foobar2000 / 系统输出）刷新左下角链路卡片。</summary>
        private void UpdateChainCard()
        {
            if (HqChainSource == null) return;
            if (UseFoobarOutput) { RenderFoobarChain(); return; }
            if (!UseHqOutput) { RenderSystemChain(); return; }
            RenderHqChain(hqLastStatus);
        }

        /// <summary>模式/滤波/调制/升频属于内部处理，切到 foobar 或系统输出时整行收起。</summary>
        private void ShowHqProcessingRows(bool show)
        {
            var vis = show ? Visibility.Visible : Visibility.Collapsed;
            HqRowMode.Visibility = vis;
            HqRow1x.Visibility = vis;
            HqRowNx.Visibility = vis;
            HqRowShaper.Visibility = vis;
            HqRowRate.Visibility = vis;
        }

        private void RenderHqChain(HqPlayerStatus? status)
        {
            HqChainTitle.Text = "HQPlayer";
            ShowHqProcessingRows(true);
            if (status == null)
            {
                HqChainSpeed.Text = "";
                HqChainSource.Text = "—";
                HqChainMode.Text = "—";
                HqChainFilter1x.Text = "—";
                HqChainFilterNx.Text = "—";
                HqChainShaper.Text = "—";
                HqChainRate.Text = "—";
                HqChainDevice.Text = "—";
                SetHqDeviceDetail("");
                HqChainDeviceState.Visibility = Visibility.Collapsed;
                return;
            }

            var cfg = hqChainState;
            var modeName = cfg != null ? HqListName(hqModes, cfg.Mode) : "";
            if (string.IsNullOrEmpty(modeName)) modeName = status.ActiveMode;
            var isPcm = modeName.Contains("PCM", StringComparison.OrdinalIgnoreCase);

            HqChainSource.Text = CurrentSourceText(status);
            HqChainMode.Text = string.IsNullOrEmpty(modeName) ? "—" : modeName;

            var f1x = cfg != null ? HqListName(hqFilters, cfg.Filter1x) : "";
            var fnx = cfg != null ? HqListName(hqFilters, cfg.FilterNx) : "";
            if (string.IsNullOrEmpty(f1x)) f1x = status.ActiveFilter;
            if (string.IsNullOrEmpty(fnx)) fnx = status.ActiveFilter;
            HqChainFilter1x.Text = string.IsNullOrEmpty(f1x) ? "—" : f1x;
            HqChainFilterNx.Text = string.IsNullOrEmpty(fnx) ? "—" : fnx;

            HqChainShaperLabel.Text = Lang.T(isPcm ? "抖动" : "调制");
            var shaper = cfg != null ? HqListName(hqShapers, cfg.Shaper) : "";
            if (string.IsNullOrEmpty(shaper)) shaper = status.ActiveShaper;
            HqChainShaper.Text = string.IsNullOrEmpty(shaper) ? "—" : shaper;

            // 升频：在播时用 HQPlayer 上报的实际输出规格（rate/bits/channels），不自己推算
            if (status.State == 2 && status.ActiveRate > 0)
            {
                var bits = status.ActiveBits > 0 ? $"/{status.ActiveBits}bit" : "";
                var ch = status.ActiveChannels > 0 ? $"/{status.ActiveChannels}ch" : "";
                HqChainRate.Text = $"{status.ActiveRate}Hz{bits}{ch}";
            }
            else if (cfg != null && hqRates.Count > 0)
            {
                var rateEntry = hqRates.FirstOrDefault(r => r.Index == cfg.Rate);
                HqChainRate.Text = rateEntry == null || rateEntry.Rate <= 0
                    ? "auto"
                    : $"{rateEntry.Rate}Hz";
            }
            else
            {
                HqChainRate.Text = status.ActiveRate > 0 ? $"{status.ActiveRate}Hz" : "auto";
            }

            // HQPlayer 在另一台机器上时，本机没有它的 settings.xml，不能拿本机配置冒充
            var hqHost = (HqHost ?? "").Trim();
            var isLocalHq = hqHost.Length == 0 ||
                            hqHost.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
                            hqHost.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                            hqHost == "::1";
            var device = isLocalHq ? HqOutputConfig.Describe() : new HqOutputDesc();
            HqChainDevice.Text = string.IsNullOrEmpty(device.Main) ? "HQPlayer" : device.Main;
            // GetRates 只有 auto 一条，说明 HQPlayer 当前没枚举到输出设备（NAA 不在线时就是这样）
            var deviceFound = hqRates.Count > 1;
            var deviceDetail = JoinDetail(device.Backend, device.Detail);
            if (string.IsNullOrEmpty(deviceDetail) && !isLocalHq)
                deviceDetail = Lang.T("远程主机") + " " + hqHost;
            SetHqDeviceDetail(deviceDetail);
            HqChainDeviceState.Text = Lang.T("未找到设备");
            HqChainDeviceState.Visibility = deviceFound ? Visibility.Collapsed : Visibility.Visible;
            HqChainSpeed.Text = status.ProcessSpeed > 0 ? $"{status.ProcessSpeed:0.0}x" : "";
            HqStatusText.Text = HqStateWord(status.State);
        }

        private void RenderFoobarChain()
        {
            HqChainTitle.Text = "Foobar2000";
            ShowHqProcessingRows(false);
            HqChainSource.Text = CurrentSourceText();
            HqChainSpeed.Text = "";
            var st = fbStatus;
            var connected = st != null;
            HqStatusDot.Fill = (Brush)FindResource(connected ? "OkBrush" : "TextDimBrush");
            if (!connected)
            {
                HqStatusText.Text = Lang.T("未连接");
                HqChainDevice.Text = "—";
                SetHqDeviceDetail("");
                HqChainDeviceState.Visibility = Visibility.Collapsed;
                return;
            }
            var state = st!.State == "playing" ? 2 : st.IsPaused ? 1 : 0;
            HqStatusText.Text = HqStateWord(state);
            HqChainDevice.Text = "Foobar2000";
            SetHqDeviceDetail(foobarActiveOutput);
            HqChainDeviceState.Visibility = Visibility.Collapsed;
        }

        private void RenderSystemChain()
        {
            HqChainTitle.Text = Lang.T("系统输出");
            ShowHqProcessingRows(false);
            HqChainSource.Text = CurrentSourceText();
            HqChainSpeed.Text = "";
            var has = systemPlayer.HasFile;
            HqStatusDot.Fill = (Brush)FindResource(has ? "OkBrush" : "TextDimBrush");
            HqStatusText.Text = has ? HqStateWord(systemPlayer.IsPlaying ? 2 : 0) : Lang.T("待播放");
            HqChainDevice.Text = Lang.T("系统输出");
            SetHqDeviceDetail("");
            HqChainDeviceState.Visibility = Visibility.Collapsed;
        }

        private void SetHqDeviceDetail(string text)
        {
            HqChainDeviceDetail.Text = text ?? "";
            HqChainDeviceDetail.ToolTip = HqChainDeviceDetail.Text.Replace('\u00A0', ' ');
            HqChainDeviceDetail.Visibility = string.IsNullOrWhiteSpace(text)
                ? Visibility.Collapsed
                : Visibility.Visible;
        }
        private async Task TryConnectHqAsync()
        {
            if (!hqOn) return;
            // HQPlayer 偶发短暂不响应，启动时最多重试 3 次
            for (var attempt = 0; attempt < 3; attempt++)
            {
                var ok = await Task.Run(() => hqPlayer.GetStatus() != null);
                if (ok)
                {
                    hqPrevState = -1;
                    hqFailCount = 0;
                    LogQqDebug(string.Format(Lang.F("HQPlayer 已连接 {0}:{1}"), HqHost, HqPort));
                    SetHqConnected(true);
                    await RefreshHqChainAsync(forceLists: true);
                    return;
                }
                await Task.Delay(1500);
            }
            LogQqDebug(string.Format(Lang.F("HQPlayer 连接失败 {0}:{1}"), HqHost, HqPort));
            SetHqConnected(false);
        }

        /// <summary>停止当前输出（系统输出与 HQPlayer 一起停，切换音源/切歌时调用）。</summary>
        private void StopOutput()
        {
            // 先结算播放上报，再停播放器（此时位置还是有效的）
            EndPlaySession(false);
            try { systemPlayer.Stop(); } catch { }
            // foobar 客户端是同步 HTTP；StopOutput 在 UI 线程上调用，
            // 连接挂起时会卡住界面，放到后台线程
            try
            {
                if (foobar.Connected)
                    _ = Task.Run(() => { try { foobar.Stop(); } catch { } });
            }
            catch { }
            fbIsPlaying = false;
            fbHadPlayed = false;
            fbPrevState = "";
            fbLastPos = 0;
            fbLastDuration = 0;
            FbClockReset();
            fbStatus = null;
            fbPlayRequestTime = DateTime.MinValue;
            hqPrevState = -1;
            hqIsPlaying = false;
            ResetHqTrackProgress();
            // 主动停下时清掉起播看门狗：切歌后还要下载，不能被上一轮的时间戳带着往前走
            hqAwaitStart = false;
            hqPlayRequestTime = DateTime.MinValue;
            if (hqPlayer.Connected)
            {
                try { hqPlayer.Stop(); } catch { }
                try { hqPlayer.ClearPlaylist(); } catch { }
            }
        }

        /// <summary>
        /// 每次把新文件交给 HQPlayer 时清掉上一首的播放残留。
        /// HQPlayer 在起播缓冲阶段会先报 state=播放、position=0，
        /// 如果沿用上一首接近末尾的位置，就会被误判成「已播完」而连跳。
        /// </summary>
        private void ResetHqTrackProgress()
        {
            hqLastPlayPos = 0;
            hqLastPlayLen = 0;
            lastHqPosition = -1;
            lastHqMoveTime = DateTime.MinValue;
            hqPlayingSince = DateTime.MinValue;
            hqPlayedThisTrack = false;
        }

        // ------------------------------------------------------------------
        // 播放队列：编辑操作
        // ------------------------------------------------------------------

        private void QueueUp_Click(object sender, RoutedEventArgs e)
        {
            var items = QueueList.SelectedItems.Cast<QueueTrack>()
                .OrderBy(x => queueTracks.IndexOf(x)).ToList();
            if (items.Count == 0) return;
            // 从最靠前的开始逐个上移
            foreach (var item in items)
            {
                int idx = queueTracks.IndexOf(item);
                if (idx <= 0) continue;
                queueTracks.Move(idx, idx - 1);
            }
            RestoreQueueSelection(items);
        }

        private void QueueDown_Click(object sender, RoutedEventArgs e)
        {
            var items = QueueList.SelectedItems.Cast<QueueTrack>()
                .OrderByDescending(x => queueTracks.IndexOf(x)).ToList();
            if (items.Count == 0) return;
            foreach (var item in items)
            {
                int idx = queueTracks.IndexOf(item);
                if (idx >= queueTracks.Count - 1) continue;
                queueTracks.Move(idx, idx + 1);
            }
            RestoreQueueSelection(items);
        }

        private void QueueDelete_Click(object sender, RoutedEventArgs e)
        {
            var items = QueueList.SelectedItems.Cast<QueueTrack>().ToList();
            if (items.Count == 0) return;
            bool removedCurrent = items.Any(x => x.IsCurrent);
            foreach (var item in items)
            {
                queueTracks.Remove(item);
            }
            if (removedCurrent)
            {
                StopPlaybackAndReset();
            }
            UpdateQueueEmptyHint();
        }

        /// <summary>停止播放并让界面回到"未在播放"状态。</summary>
        private void StopPlaybackAndReset()
        {
            lastPlayStart = DateTime.UtcNow;
            StopOutput();
            isPlaying = false;
            hqIsPlaying = false;
            hqPrevState = -1;
            SyncPlayIcon();
            UpdateNowPlayingInfo(Lang.T("未在播放"), "", "");
            ShowNoLyrics();
            settings.LastSongPath = null;
            settings.LastSongTitle = null;
            settings.LastSongSinger = null;
            settings.LastSongSource = null;
            settings.LastSongPosition = 0;
            SaveSettings();
            SetStatus(Lang.T("已停止播放"));
        }

        private void QueueSelectAll_Click(object sender, RoutedEventArgs e)
        {
            if (QueueSelectAll.IsChecked == true)
            {
                // 全选需要 Extended 模式：未开启选择模式时自动进入（并同步选择模式开关）
                if (QueueList.SelectionMode != SelectionMode.Extended)
                {
                    QueueSelectModeBtn.IsChecked = true;
                    queueSelectMode = true;
                    QueueList.SelectionMode = SelectionMode.Extended;
                }
                QueueList.SelectAll();
            }
            else
            {
                QueueList.UnselectAll();
            }
        }

        private void RestoreQueueSelection(List<QueueTrack> items)
        {
            QueueList.SelectedItems.Clear();
            foreach (var item in items)
            {
                if (queueTracks.Contains(item))
                {
                    QueueList.SelectedItems.Add(item);
                }
            }
            UpdateQueueEmptyHint();
        }

        private void UpdateQueueEmptyHint()
        {
            if (QueueEmptyHint != null)
            {
                QueueEmptyHint.Text = queueTracks.Count == 0 ? "（空）" : $"共 {queueTracks.Count} 首";
            if (loaded) SaveQueueSnapshot();
            }
        }

        private void AddToQueue(QueueTrack track)
        {
            // 同路径已在队列：移到队尾并标为当前
            var existing = queueTracks.FirstOrDefault(x => x.Path == track.Path);
            if (existing != null)
            {
                foreach (var t in queueTracks) t.IsCurrent = false;
                existing.IsCurrent = true;
                queueTracks.Move(queueTracks.IndexOf(existing), queueTracks.Count - 1);
            }
            else
            {
                foreach (var t in queueTracks) t.IsCurrent = false;
                track.IsCurrent = true;
                queueTracks.Add(track);
            }
            UpdateQueueEmptyHint();
            QueueList.ScrollIntoView(queueTracks[^1]);
        }

        /// <summary>把当前播放队列序列化到设置（重启后恢复用）。</summary>
        private void SaveQueueSnapshot(bool force = false)
        {
            try
            {
                var now = DateTime.UtcNow;
                if (!force && (now - lastQueueSave).TotalMilliseconds < 1500) return;
                lastQueueSave = now;
                settings.SavedQueue = queueTracks.Select(t => new AppSettings.SavedQueueItem
                {
                    Title = t.Title,
                    Singer = t.Singer,
                    Source = t.Source,
                    Path = t.Path,
                    QqMid = t.QqMid,
                    AlbumMid = t.AlbumMid,
                        MediaMid = t.QqSong?.MediaMid ?? "",
                        SongType = t.QqSong?.SongType ?? 0,
                    QualityName = t.QualityName,
                    IsCurrent = t.IsCurrent
                }).ToList();
                SaveSettings();
            }
            catch
            {
                // 忽略保存失败
            }
        }

        /// <summary>启动时恢复上次播放队列；无快照时回退到单曲恢复。</summary>
        private void RestoreQueue()
        {
            try
            {
                if (settings.SavedQueue == null || settings.SavedQueue.Count == 0)
                {
                    TryResumeLastSong();
                    return;
                }
                queueTracks.Clear();
                currentQueueIndex = -1;
                foreach (var item in settings.SavedQueue)
                {
                    var track = new QueueTrack
                    {
                        Title = item.Title,
                        Singer = item.Singer,
                        Source = item.Source,
                        Path = item.Path,
                        QqMid = item.QqMid,
                        AlbumMid = item.AlbumMid,
                        QqSong = string.IsNullOrEmpty(item.QqMid)
                            ? null
                            : new QqSongItem
                            {
                                Mid = item.QqMid,
                                Title = item.Title,
                                Singer = item.Singer,
                                AlbumMid = item.AlbumMid,
                                MediaMid = item.MediaMid,
                                SongType = item.SongType
                            },
                        IsCurrent = item.IsCurrent
                    };
                    track.QualityName = item.QualityName;
                    queueTracks.Add(track);
                    if (item.IsCurrent)
                        currentQueueIndex = queueTracks.Count - 1;
                }
                UpdateQueueEmptyHint();

                if (currentQueueIndex >= 0 && currentQueueIndex < queueTracks.Count)
                {
                    var cur = queueTracks[currentQueueIndex];
                    if (settings.ResumeMode >= 2 && !string.IsNullOrEmpty(cur.Path) && File.Exists(cur.Path))
                    {
                        // 缓存文件仍在：直接恢复播放
                        if (!UseHqOutput) systemPlayer.Load(cur.Path);
                        isPlaying = false;
                        SyncPlayIcon();
                        UpdateNowPlayingInfo(cur.Title, cur.Singer, cur.Source);
                        ShowNoLyrics();
                        if (cur.QqSong != null)
                            _ = LoadQqSongMetaAsync(cur.QqSong);
                        if (!UseHqOutput && settings.LastSongPosition > 0)
                            systemPlayer.SeekTo(TimeSpan.FromSeconds(settings.LastSongPosition));
                        SetStatus(string.Format(Lang.F("已恢复播放队列（{0} 首）"), queueTracks.Count));
                    }
                    else if (settings.ResumeMode >= 1)
                    {
                        // 恢复显示上次歌曲（未加载时点击播放自动下载）
                        SyncPlayIcon();
                        UpdateNowPlayingInfo(cur.Title, cur.Singer, cur.Source);
                        ShowNoLyrics();
                        if (cur.QqSong != null)
                            _ = LoadQqSongMetaAsync(cur.QqSong);
                        if (!UseHqOutput && !string.IsNullOrEmpty(cur.Path) && File.Exists(cur.Path))
                            systemPlayer.Load(cur.Path);
                        SetStatus(string.Format(Lang.F("播放队列已恢复（{0} 首），点击播放"), queueTracks.Count));
                    }
                }
            }
            catch (Exception ex)
            {
                LogQqDebug("恢复队列失败: " + ex.Message);
            }
        }
        private void TryResumeLastSong()
        {
            try
            {
                if (settings.ResumeMode <= 0) return;
                if (string.IsNullOrEmpty(settings.LastSongPath)) return;
                if (!File.Exists(settings.LastSongPath)) return;

                if (!UseHqOutput) systemPlayer.Load(settings.LastSongPath);
                isPlaying = false;
                SyncPlayIcon();
                var title = settings.LastSongTitle ?? Path.GetFileNameWithoutExtension(settings.LastSongPath);
                UpdateNowPlayingInfo(title,
                    settings.LastSongSinger ?? "",
                    settings.LastSongSource ?? "本地文件");
                ShowNoLyrics();
                AddToQueue(new QueueTrack
                {
                    Title = title,
                    Singer = settings.LastSongSinger ?? "",
                    Source = settings.LastSongSource ?? "本地文件",
                    Path = settings.LastSongPath,
                    IsCurrent = true
                });

                if (!UseHqOutput && settings.ResumeMode >= 2 && settings.LastSongPosition > 0)
                {
                    systemPlayer.SeekTo(TimeSpan.FromSeconds(settings.LastSongPosition));
                }
                SetStatus(Lang.T("已恢复上次播放（点击播放继续）"));
            }
            catch
            {
                // 文件损坏/不可读则忽略，保持"未在播放"
            }
        }

        // ------------------------------------------------------------------
        // 导航
        // ------------------------------------------------------------------

        private void Nav_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn)
            {
                ShowView((string)btn.Tag);
            }
        }

        private void ShowView(string tag)
        {
            bool stream = tag == "stream";
            bool qqSource = stream && IsQqSource();
            QueuePanel.Visibility = tag == "queue" ? Visibility.Visible : Visibility.Collapsed;
            QqPanel.Visibility = qqSource ? Visibility.Visible : Visibility.Collapsed;
            StreamPanel.Visibility = stream && !qqSource ? Visibility.Visible : Visibility.Collapsed;
            SettingsPanel.Visibility = tag == "settings" ? Visibility.Visible : Visibility.Collapsed;
            ViewTitle.Text = tag switch
            {
                "stream" => qqSource ? Lang.T("QQ音乐") : Lang.T("流媒体"),
                "settings" => "设置",
                _ => "播放队列"
            };
            if (stream)
            {
                if (qqSource)
                    _ = EnterQqViewAsync();
                else
                    _ = EnsureBrowserAsync();
            }
            UpdateNavHighlight(tag);
            UpdateJumpButtons();
        }

        private bool IsQqSource() =>
            SourceCombo.SelectedItem is ComboBoxItem item && item.Tag is string tag && tag == "https://y.qq.com";

        private void UpdateNavHighlight(string tag)
        {
            foreach (Button btn in new[] { NavQueue, NavStream, NavSettings })
            {
                bool selected = (string)btn.Tag == tag;
                btn.Foreground = selected
                    ? (Brush)FindResource("AccentBrush")
                    : (Brush)FindResource("TextSecondaryBrush");
                btn.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
                btn.Background = selected
                    ? (Brush)FindResource("AccentDimBrush")
                    : Brushes.Transparent;
            }
        }

        // ------------------------------------------------------------------
        // 设置：加载 / 保存
        // ------------------------------------------------------------------

        private void ApplySettings()
        {
            if (settings.SourceIndex >= 0 && settings.SourceIndex < SourceCombo.Items.Count)
            {
                SourceCombo.SelectedIndex = settings.SourceIndex;
            }
            if (settings.OutputIndex >= 0 && settings.OutputIndex < OutputCombo.Items.Count)
            {
                OutputCombo.SelectedIndex = settings.OutputIndex;
            }

            switch (settings.BufferOption)
            {
                case 0: Buf256.IsChecked = true; break;
                case 2: Buf1G.IsChecked = true; break;
                case 3: BufCustom.IsChecked = true; break;
                default: Buf512.IsChecked = true; break;
            }
            BufCustomValue.Text = settings.CustomBufferMb.ToString();
            BufCount.IsChecked = settings.CacheCountMode == 1;
            BufCountValue.Text = settings.CacheCount.ToString();
            CachePathBox.Text = settings.ResolvedCachePath;
            PreCacheBox.Text = settings.PrecacheCount.ToString();
            AutoStartCheck.IsChecked = settings.AutoStart;
            LyricOffsetBox.Text = settings.LyricOffsetMs.ToString();

            hqOn = settings.HqEnabled;
            HqToggle.Content = hqOn ? Lang.T("升频：开") : Lang.T("升频：关");
            HqToggle.Background = hqOn
                ? (Brush)FindResource("OkBrush")
                : (Brush)FindResource("TextDimBrush");
            if (settings.HqPort.Trim() == "10020") settings.HqPort = "4321"; // 旧默认端口迁移
            HqAddressBox.Text = settings.HqAddress;
            HqPortBox.Text = settings.HqPort;
            HqAutoStartCheck.IsChecked = settings.AutoStartHqPlayer;
            HqExePathBox.Text = settings.HqPlayerExePath ?? "";
            RemoteCtrlCheck.IsChecked = settings.RemoteControlEnabled;
            if (settings.Language == 1) LangZh.IsChecked = true;
            else if (settings.Language == 2) LangEn.IsChecked = true;
            else LangAuto.IsChecked = true;
            UpdateIntervalCombo.SelectedIndex = Math.Clamp(settings.UpdateCheckInterval, 0, 4);

            ShowMemCheck.IsChecked = settings.ShowMem;
            ShowCpuCheck.IsChecked = settings.ShowCpu;
            UpdateStatsVisibility();

            switch (settings.ResumeMode)
            {
                case 0: ResumeOff.IsChecked = true; break;
                case 1: ResumeSong.IsChecked = true; break;
                default: ResumeFull.IsChecked = true; break;
            }
            if (settings.QqApiQualityIndex >= 0 && settings.QqApiQualityIndex < QqApiQualityCombo.Items.Count)
            {
                QqApiQualityCombo.SelectedIndex = settings.QqApiQualityIndex;
            }
            if (settings.QqQualityIndex >= 0 && settings.QqQualityIndex < QqQualityCombo.Items.Count)
            {
                QqQualityCombo.SelectedIndex = settings.QqQualityIndex;
            }
        }

        private void SaveSettings()
        {
            settings.SourceIndex = SourceCombo.SelectedIndex;
            settings.OutputIndex = OutputCombo.SelectedIndex;
            settings.BufferOption = Buf256.IsChecked == true ? 0
                : Buf1G.IsChecked == true ? 2
                : BufCustom.IsChecked == true ? 3 : 1;
            settings.CustomBufferMb = int.TryParse(BufCustomValue.Text, out var mb) ? mb : settings.CustomBufferMb;
            settings.CacheCountMode = BufCount.IsChecked == true ? 1 : 0;
            settings.CacheCount = int.TryParse(BufCountValue.Text, out var cnt) && cnt > 0 ? cnt : 5;
            settings.CachePath = CachePathBox.Text.Trim();
            settings.AutoStart = AutoStartCheck.IsChecked == true;
            settings.LyricOffsetMs = int.TryParse(LyricOffsetBox.Text, out var lo) ? lo : 400;
            settings.HqEnabled = hqOn;
            settings.HqAddress = HqAddressBox.Text.Trim();
            settings.HqPort = HqPortBox.Text.Trim();
            settings.AutoStartHqPlayer = HqAutoStartCheck.IsChecked == true;
            settings.HqPlayerExePath = HqExePathBox.Text.Trim();
            settings.RemoteControlEnabled = RemoteCtrlCheck.IsChecked == true;
            settings.ShowMem = ShowMemCheck.IsChecked == true;
            settings.ShowCpu = ShowCpuCheck.IsChecked == true;
            settings.ResumeMode = ResumeOff.IsChecked == true ? 0
                : ResumeSong.IsChecked == true ? 1 : 2;
            settings.QqApiQualityIndex = QqApiQualityCombo.SelectedIndex;
            settings.QqQualityIndex = QqQualityCombo.SelectedIndex;
            settings.Save();
        }

        private void ResumeMode_Changed(object sender, RoutedEventArgs e)
        {
            if (loaded) SaveSettings();
        }

        private void SourceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded) return; // InitializeComponent 期间的默认选中不处理
            if (loaded) SaveSettings();
            if (SourceCombo.SelectedItem is ComboBoxItem item && item.Tag is string tag)
            {
                if (tag == "queue")
                {
                    ShowView("queue");
                }
                else
                {
                    ShowView("stream");
                }
            }
        }

        private void OutputCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!loaded) return;
            StopOutput();
            if (UseHqOutput) _ = TryConnectHqAsync();
            UpdateChainCard();
            SaveSettings();
        }

        private void QqQualityCombo_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (loaded) SaveSettings();
        }

        private void BufferOption_Changed(object sender, RoutedEventArgs e)
        {
            if (loaded) SaveSettings();
        }

        private void BufCustom_Changed(object sender, TextChangedEventArgs e)
        {
            if (loaded) SaveSettings();
        }

        private void BufCount_Changed(object sender, TextChangedEventArgs e)
        {
            if (loaded) SaveSettings();
        }

        /// <summary>开机自启：写/删 HKCU 注册表 Run 项（优先 Launcher，缺失时用主程序）。</summary>
        private void AutoStart_Changed(object sender, RoutedEventArgs e)
        {
            try
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
                if (AutoStartCheck.IsChecked == true)
                {
                    var launcher = Path.Combine(AppContext.BaseDirectory, "AuralDesk.Launcher.exe");
                    var exe = File.Exists(launcher)
                        ? launcher
                        : Path.Combine(AppContext.BaseDirectory, "AuralDesk.exe");
                    key?.SetValue("AuralDesk", "\"" + exe + "\"");
                }
                else
                {
                    key?.DeleteValue("AuralDesk", throwOnMissingValue: false);
                }
            }
            catch
            {
                // 注册表写入失败不阻塞
            }
            if (loaded) SaveSettings();
        }

        private void HqFields_Changed(object sender, TextChangedEventArgs e)
        {
            if (!loaded) return;
            hqPlayer.UpdateEndpoint(HqHost, HqPort);
            if (hqOn) _ = TryConnectHqAsync();
            SaveSettings();
        }

        private void HqAutoStart_Changed(object sender, RoutedEventArgs e)
        {
            if (loaded) SaveSettings();
        }

        private void HqExePath_Changed(object sender, TextChangedEventArgs e)
        {
            if (loaded) SaveSettings();
        }

        private void HqLocate_Click(object sender, RoutedEventArgs e)
        {
            var exe = HqInstallationDetector.LocateExe();
            if (!string.IsNullOrEmpty(exe))
            {
                HqExePathBox.Text = exe;
                SaveSettings();
                SetStatus(Lang.T("已自动定位 HQPlayer：") + exe);
            }
            else
            {
                SetStatus(Lang.T("未自动定位到 HQPlayer，请手动选择，或先安装 HQPlayer"));
            }
        }

        private void HqExeBrowse_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "选择 HQPlayer 主程序",
                Filter = Lang.T("可执行程序 (*.exe)|*.exe"),
                CheckFileExists = true
            };
            if (!string.IsNullOrWhiteSpace(HqExePathBox.Text))
                dlg.InitialDirectory = Path.GetDirectoryName(HqExePathBox.Text.Trim());
            if (dlg.ShowDialog(this) == true)
            {
                HqExePathBox.Text = dlg.FileName;
                SaveSettings();
            }
        }

        // ---------------- HQPlayer 音量（dB） ----------------

        private void HqVolumeBox_GotFocus(object sender, RoutedEventArgs e) => hqVolumeEditing = true;

        private void HqVolumeBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            ApplyHqVolumeFromBox();
            Keyboard.ClearFocus();
        }

        private void HqVolumeBox_LostFocus(object sender, RoutedEventArgs e)
        {
            hqVolumeEditing = false;
            if (!ApplyHqVolumeFromBox())
                HqVolumeBox.Text = hqVolume.ToString("0.#", CultureInfo.InvariantCulture);
        }

        private void HqVolMinus_Click(object sender, RoutedEventArgs e) => ApplyHqVolume(hqVolume - 1);
        private void HqVolPlus_Click(object sender, RoutedEventArgs e) => ApplyHqVolume(hqVolume + 1);

        private bool ApplyHqVolumeFromBox()
        {
            if (!double.TryParse(HqVolumeBox.Text.Trim(), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out var v))
                return false;
            ApplyHqVolume(v);
            return true;
        }

        /// <summary>设置 HQPlayer 音量；这是播放链路上的数字音量，和系统音量互不影响。</summary>
        private void ApplyHqVolume(double db)
        {
            db = Math.Clamp(Math.Round(db, 1), -80, 20);
            hqVolume = db;
            if (HqVolumeBox != null)
                HqVolumeBox.Text = db.ToString("0.#", CultureInfo.InvariantCulture);
            _ = Task.Run(() => hqPlayer.SetVolume(db));
        }

        // ------------------------------------------------------------------
        // 局域网遥控
        // ------------------------------------------------------------------

        private void RemoteCtrl_Changed(object sender, RoutedEventArgs e)
        {
            if (!loaded) return;
            ApplyRemoteControl();
            SaveSettings();
        }

        private void ApplyRemoteControl()
        {
            if (RemoteCtrlCheck.IsChecked == true)
            {
                remoteControl.Start(
                    RemoteGetStatus, RemoteControlAction, RemoteSeek,
                    RemoteGetQueue, RemoteGetLyric, RemoteQqState, RemoteQqAction);
                LogQqDebug("局域网遥控已开启");
            }
            else
            {
                remoteControl.Stop();
                LogQqDebug("局域网遥控已关闭");
            }
            UpdateRemoteStatusText();
        }

        private void UpdateRemoteStatusText()
        {
            if (RemoteCtrlAddress == null) return;
            if (RemoteCtrlCheck.IsChecked == true)
            {
                var ip = GetLocalIpAddress();
                RemoteCtrlAddress.Text = string.IsNullOrEmpty(ip)
                    ? $"http://<局域网IP>:{RemoteControlServer.HttpPort}（未检测到局域网地址）"
                    : $"http://{ip}:{RemoteControlServer.HttpPort}";
            }
            else
            {
                RemoteCtrlAddress.Text = Lang.T("未开启");
            }
        }

        private static string? GetLocalIpAddress()
        {
            try
            {
                foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up)
                        continue;
                    if (ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback)
                        continue;
                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                        {
                            var ip = ua.Address.ToString();
                            if (!ip.StartsWith("169.254", StringComparison.Ordinal))
                                return ip;
                        }
                    }
                }
            }
            catch { }
            return null;
        }

        private RemoteSongInfo? RemoteGetStatus()
        {
            return Dispatcher.Invoke(() =>
            {
                var cur = currentQueueIndex >= 0 && currentQueueIndex < queueTracks.Count
                    ? queueTracks[currentQueueIndex]
                    : null;
                double pos, len;
                if (UseHqOutput)
                {
                    pos = playbackPos.TotalSeconds;
                    len = totalDurationSeconds;
                }
                else if (UseFoobarOutput && fbStatus != null)
                {
                    pos = FbElapsedSeconds();
                    len = fbStatus.Duration > 0 ? fbStatus.Duration : totalDurationSeconds;
                }
                else if (systemPlayer.HasFile)
                {
                    pos = systemPlayer.Position.TotalSeconds;
                    len = systemPlayer.Length.TotalSeconds;
                }
                else
                {
                    pos = playbackPos.TotalSeconds;
                    len = totalDurationSeconds;
                }
                return new RemoteSongInfo
                {
                    Title = cur?.Title ?? "未在播放",
                    Singer = cur?.Singer ?? "",
                    Source = cur?.Source ?? "",
                    Mid = cur?.QqMid ?? "",
                    Position = pos,
                    Length = len,
                    Playing = NowPlaying,
                    HqConnected = hqLastStatus != null,
                    HqState = hqLastStatus?.State ?? 0,
                    HqTrack = hqLastStatus?.Track ?? 0,
                    HqTracksTotal = hqLastStatus?.TracksTotal ?? 0,
                    HqVolume = hqLastStatus?.Volume ?? hqVolume,
                    HqSong = hqLastStatus?.Song ?? "",
                    HqMode = hqLastStatus?.ActiveMode ?? "",
                    HqRate = hqLastStatus?.ActiveRate ?? 0,
                    Lang = Lang.IsEnglish ? "en" : "zh"
                };
            });
        }

        private void RemoteControlAction(string action)
        {
            _ = Dispatcher.BeginInvoke(new Action(() =>
            {
                switch (action)
                {
                    case "toggle":
                        Play_Click(null!, new RoutedEventArgs());
                        break;
                    case "next":
                        Next_Click(null!, new RoutedEventArgs());
                        break;
                    case "prev":
                        Prev_Click(null!, new RoutedEventArgs());
                        break;
                }
            }));
        }

        private void RemoteSeek(double position)
        {
            _ = Dispatcher.BeginInvoke(new Action(() =>
            {
                if (UseHqOutput)
                {
                    try { hqPlayer.Seek(position); } catch { }
                }
                else if (systemPlayer.HasFile)
                {
                    systemPlayer.SeekTo(TimeSpan.FromSeconds(position));
                }
                ReportPlaySeek(position);
            }));
        }

        private List<RemoteQueueEntry> RemoteGetQueue()
        {
            return Dispatcher.Invoke(() =>
            {
                var list = new List<RemoteQueueEntry>();
                for (var i = 0; i < queueTracks.Count; i++)
                {
                    list.Add(new RemoteQueueEntry
                    {
                        Title = queueTracks[i].Title,
                        Singer = queueTracks[i].Singer,
                        IsCurrent = i == currentQueueIndex
                    });
                }
                return list;
            });
        }

        private RemoteLyricData? RemoteGetLyric()
        {
            return Dispatcher.Invoke(() =>
            {
                if (lyricEntries.Count == 0)
                    return null;
                var data = new RemoteLyricData();
                foreach (var (time, main, trans) in lyricEntries)
                {
                    data.Lines.Add(new RemoteLyricLine
                    {
                        Time = time.TotalSeconds,
                        Main = main,
                        Trans = trans
                    });
                }
                data.ActiveIndex = activeLyricIndex;
                return data;
            });
        }

        /// <summary>手机端远控：流媒体 + 播放队列完整状态镜像（JSON 字符串）。</summary>
        private string RemoteQqState(int qstart, int qcount)
        {
            return Dispatcher.Invoke(() =>
            {
                string view = QqSearchOverlay?.Visibility == Visibility.Visible ? "searchOnline"
                    : QqSingerView?.Visibility == Visibility.Visible ? "singer"
                    : QqAlbumScroller?.Visibility == Visibility.Visible ? "albums"
                    : QqHomeScroller?.Visibility == Visibility.Visible ? "home"
                    : QqPlaylistScroller?.Visibility == Visibility.Visible ? "playlists"
                    : QqSongScroller?.Visibility == Visibility.Visible ? "songs"
                    : "home";
                // 缓存标记：扫目录有 IO 开销，结果缓存 3 秒避免每次轮询阻塞 UI
                var cachedMids = GetCachedMids();
                var songs = qqSongs.Select(s => new
                {
                    mid = s.Mid,
                    title = s.Title,
                    singer = s.Singer,
                    duration = s.Duration,
                    albumMid = s.AlbumMid,
                    cached = cachedMids.Contains(s.Mid),
                    isFav = s.IsFav,
                    download = GetQqDownloadProgress(s.Mid)
                });
                var playlists = qqPlaylists.Select(p => new { id = p.Id, name = p.Name, info = p.Info });
                var homeCards = qqHomeCards.Select(c => new { type = c.Type, title = c.Title, sub = c.Sub });
                var searchSongs = qqSearchSongs.Select(s => new
                {
                    mid = s.Mid, title = s.Title, singer = s.Singer, duration = s.Duration, isFav = s.IsFav
                });
                var searchAlbums = qqSearchAlbums.Select(a => new
                {
                    albumMid = a.AlbumMid, name = a.Name, singer = a.Singer, date = a.Date,
                    coverUrl = a.CoverUrl, isFav = a.IsFav
                });
                var searchSingers = qqSearchSingers.Select(s => new
                {
                    singerMid = s.SingerMid, name = s.Name, pic = s.Pic,
                    songNum = s.SongNum, albumNum = s.AlbumNum
                });
                var singerSongs = qqSingerSongs.Select(s => new
                {
                    mid = s.Mid, title = s.Title, singer = s.Singer, duration = s.Duration, album = s.Album,
                    isFav = s.IsFav
                });
                var singerAlbums = qqSingerAlbums.Select(a => new
                {
                    albumMid = a.AlbumMid, name = a.Name, date = a.Date, coverUrl = a.CoverUrl, isFav = a.IsFav
                });
                var favAlbums = qqAlbums.Select(a => new
                {
                    albumMid = a.AlbumMid, name = a.Name, singer = a.Singer, date = a.Date,
                    coverUrl = a.CoverUrl, isFav = a.IsFav
                });
                var queue = new List<object>();
                for (var i = qstart; i < queueTracks.Count && i < qstart + qcount; i++)
                {
                    queue.Add(new
                    {
                        idx = i,
                        mid = queueTracks[i].QqMid,
                        title = queueTracks[i].Title,
                        singer = queueTracks[i].Singer,
                        isCurrent = i == currentQueueIndex,
                        isFav = queueTracks[i].IsFav,
                        cache = queueTracks[i].CacheState,
                        download = queueTracks[i].DownloadProgress,
                        cached = !string.IsNullOrEmpty(queueTracks[i].QqMid) &&
                                 cachedMids.Contains(queueTracks[i].QqMid)
                    });
                }
                var cur = currentQueueIndex >= 0 && currentQueueIndex < queueTracks.Count
                    ? queueTracks[currentQueueIndex]
                    : null;
                double pos, len;
                if (UseHqOutput)
                {
                    pos = playbackPos.TotalSeconds;
                    len = totalDurationSeconds;
                }
                else if (UseFoobarOutput && fbStatus != null)
                {
                    pos = FbElapsedSeconds();
                    len = fbStatus.Duration > 0 ? fbStatus.Duration : totalDurationSeconds;
                }
                else if (systemPlayer.HasFile)
                {
                    pos = systemPlayer.Position.TotalSeconds;
                    len = systemPlayer.Length.TotalSeconds;
                }
                else
                {
                    pos = playbackPos.TotalSeconds;
                    len = totalDurationSeconds;
                }
                return JsonSerializer.Serialize(new
                {
                    view,
                    qqTab,
                    listTitle = QqListTitle?.Text ?? "",
                    songs,
                    playlists,
                    homeCards,
                    searchSongs,
                    searchAlbums,
                    searchSingers,
                    searchTab = currentSearchTab,
                    singerName = QqSingerName?.Text ?? "",
                    singerDesc = QqSingerDescText?.Text ?? "",
                    singerTab = currentSingerTab,
                    singerSongs,
                    singerAlbums,
                    favAlbums,
                    queue,
                    currentIndex = currentQueueIndex,
                    playing = NowPlaying,
                    curTitle = cur?.Title ?? Lang.T("notPlaying"),
                    curSinger = cur?.Singer ?? "",
                    curSource = cur?.Source ?? "",
                    position = pos,
                    length = len,
                    queueTotal = queueTracks.Count,
                    queueMore = qstart + qcount < queueTracks.Count,
                    hqConnected = hqLastStatus != null,
                    hqState = hqLastStatus?.State ?? 0,
                    hqTrack = hqLastStatus?.Track ?? 0,
                    hqTracksTotal = hqLastStatus?.TracksTotal ?? 0,
                    hqVolume = hqLastStatus?.Volume ?? hqVolume,
                    hqSong = hqLastStatus?.Song ?? "",
                    hqMode = hqLastStatus?.ActiveMode ?? "",
                    hqRate = hqLastStatus?.ActiveRate ?? 0,
                    lang = Lang.IsEnglish ? "en" : "zh"
                });
            });
        }

        private HashSet<string> GetCachedMids()
        {
            if ((DateTime.UtcNow - cachedMidsTime).TotalSeconds > 3 || cachedMidsList.Count == 0)
            {
                var list = new List<string>();
                try
                {
                    foreach (var f in Directory.GetFiles(CacheDir))
                    {
                        var name = Path.GetFileName(f);
                        var idx = name.IndexOf('_');
                        if (idx > 0) list.Add(name[..idx]);
                    }
                }
                catch { }
                cachedMidsList = list;
                cachedMidsTime = DateTime.UtcNow;
            }
            return new HashSet<string>(cachedMidsList, StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>当前歌曲下载进度（0~1），未在下载返回 -1。</summary>
        private double GetQqDownloadProgress(string mid)
        {
            lock (qqDownloadProgress)
                return qqDownloadProgress.TryGetValue(mid, out var p) ? p : -1;
        }

        /// <summary>手机端远控动作分发（在主线程执行）。</summary>
        private void RemoteQqAction(string json)
        {
            _ = Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    using var doc = JsonDocument.Parse(json);
                    var r = doc.RootElement;
                    var action = r.TryGetProperty("action", out var a) ? a.GetString() ?? "" : "";
                    LogQqDebug("远控动作: " + json);
                    switch (action)
                    {
                        case "home":
                            _ = ShowQqHomeAsync();
                            break;
                        case "playlists":
                        case "songlists":
                            // 手机端「账户下的歌单」：确保电脑端先切到流媒体页，再打开歌单列表
                            ShowView("stream");
                            QqEmptyHint.Visibility = Visibility.Collapsed;
                            _ = LoadQqPlaylistsAsync();
                            break;
                        case "openPlaylist":
                            if (r.TryGetProperty("id", out var pid))
                            {
                                var plId = JsonToLong(pid);
                                if (plId > 0)
                                {
                                    qqTab = "playlists";
                                    currentPlaylistId = plId;
                                    currentPlaylistName = r.TryGetProperty("name", out var pn) ? pn.GetString() ?? Lang.T("歌单") : Lang.T("歌单");
                                    QqHomeScroller.Visibility = Visibility.Collapsed;
                                    QqPlaylistScroller.Visibility = Visibility.Collapsed;
                                    QqSongScroller.Visibility = Visibility.Visible;
                                    QqBackToPlaylists.Visibility = Visibility.Visible;
                                    QqEmptyHint.Visibility = Visibility.Collapsed;
                                    qqSongs.Clear();
                                    _ = LoadQqPlaylistSongsAsync(reset: true);
                                }
                            }
                            break;
                        case "fav":
                            qqTab = "fav";
                            QqHomeScroller.Visibility = Visibility.Collapsed;
                            QqPlaylistScroller.Visibility = Visibility.Collapsed;
                            QqSongScroller.Visibility = Visibility.Visible;
                            QqBackToPlaylists.Visibility = Visibility.Collapsed;
                            qqSongs.Clear();
                            qqShownMids.Clear();
                            QqEmptyHint.Visibility = Visibility.Collapsed;
                            _ = LoadQqFavAsync(reset: true);
                            break;
                        case "daily30":
                            QqHomeScroller.Visibility = Visibility.Collapsed;
                            QqPlaylistScroller.Visibility = Visibility.Collapsed;
                            QqSongScroller.Visibility = Visibility.Visible;
                            QqBackToPlaylists.Visibility = Visibility.Collapsed;
                            QqEmptyHint.Visibility = Visibility.Collapsed;
                            _ = LoadDaily30Async();
                            break;
                        case "radar":
                            QqHomeScroller.Visibility = Visibility.Collapsed;
                            QqPlaylistScroller.Visibility = Visibility.Collapsed;
                            QqSongScroller.Visibility = Visibility.Visible;
                            QqBackToPlaylists.Visibility = Visibility.Collapsed;
                            QqEmptyHint.Visibility = Visibility.Collapsed;
                            _ = EnterRadarModeAsync();
                            break;
                        case "search":
                            if (r.TryGetProperty("keyword", out var kw))
                            {
                                QqSearchBox.Text = kw.GetString() ?? "";
                                _ = DoQqSearchAsync(reset: true);
                            }
                            break;
                        case "searchOnline":
                            if (r.TryGetProperty("keyword", out var kw2))
                            {
                                qqBackTarget = "home"; // 手机端从主页发起搜索，返回=主页
                                QqOnlineSearchBox.Text = kw2.GetString() ?? "";
                                QqSearchOverlay.Visibility = Visibility.Visible;
                                ShowView("stream"); // 确保电脑端切到流媒体页显示搜索弹窗
                                _ = DoQqOnlineSearchAsync();
                            }
                            break;
                        case "searchTab":
                            if (r.TryGetProperty("tab", out var stEl))
                                ShowQqSearchTab(stEl.GetString() ?? "song");
                            break;
                        case "openAlbum":
                            if (r.TryGetProperty("albumMid", out var amEl))
                            {
                                var album = new QqAlbumInfo
                                {
                                    AlbumMid = amEl.GetString() ?? "",
                                    Name = r.TryGetProperty("name", out var anEl) ? anEl.GetString() ?? Lang.T("专辑") : Lang.T("专辑")
                                };
                                if (album.AlbumMid.Length > 0)
                                    _ = OpenAlbumAsync(album);
                            }
                            break;
                        case "openSinger":
                            if (r.TryGetProperty("singerMid", out var smEl))
                            {
                                var singer = new QqSingerInfo
                                {
                                    SingerMid = smEl.GetString() ?? "",
                                    Name = r.TryGetProperty("name", out var snEl) ? snEl.GetString() ?? Lang.T("歌手") : Lang.T("歌手")
                                };
                                if (singer.SingerMid.Length > 0)
                                    _ = OpenSingerAsync(singer);
                            }
                            break;
                        case "singerTab":
                            if (r.TryGetProperty("tab", out var sgtEl) && currentSingerMid.Length > 0)
                            {
                                var tab = sgtEl.GetString() ?? "songs";
                                currentSingerTab = tab;
                                QqSingerFilterBox.Text = "";
                                QqSingerSongList.Visibility = tab == "songs" ? Visibility.Visible : Visibility.Collapsed;
                                QqSingerAlbumList.Visibility = tab == "albums" ? Visibility.Visible : Visibility.Collapsed;
                                if (tab == "songs" && qqSingerSongs.Count == 0)
                                    _ = LoadSingerSongsAsync(reset: true);
                                else if (tab == "albums" && qqSingerAlbums.Count == 0)
                                    _ = LoadSingerAlbumsAsync(reset: true);
                            }
                            break;
                        case "favAlbums":
                            QqHomeScroller.Visibility = Visibility.Collapsed;
                            QqPlaylistScroller.Visibility = Visibility.Collapsed;
                            QqSongScroller.Visibility = Visibility.Collapsed;
                            QqSingerView.Visibility = Visibility.Collapsed;
                            QqSearchOverlay.Visibility = Visibility.Collapsed;
                            QqAlbumScroller.Visibility = Visibility.Visible;
                            QqListTitle.Text = Lang.T("收藏的专辑");
                            _ = LoadQqFavAlbumsAsync();
                            break;
                        case "loadMore":
                            _ = LoadQqNextPageAsync();
                            break;
                        case "random":
                            RandomPlay_Click(null!, new RoutedEventArgs());
                            break;
                        case "play":
                            if (r.TryGetProperty("mid", out var midEl))
                            {
                                var mid = midEl.GetString() ?? "";
                                var song = qqSongs.FirstOrDefault(s => s.Mid == mid);
                                if (song == null)
                                    song = qqSearchSongs.FirstOrDefault(s => s.Mid == mid);
                                if (song == null)
                                    song = qqSingerSongs.FirstOrDefault(s => s.Mid == mid);
                                if (song != null)
                                {
                                    if (qqSingerSongs.Contains(song))
                                        _ = PlayQqSongWithPlaylistAsync(song, qqSingerSongs.ToList());
                                    else if (qqSearchSongs.Contains(song))
                                        _ = PlayQqSongWithPlaylistAsync(song, qqSearchSongs.ToList());
                                    else
                                        _ = PlayQqSongWithPlaylistAsync(song);
                                }
                            }
                            break;
                        case "toggleFav":
                            if (r.TryGetProperty("mid", out var favMidEl))
                            {
                                var favMid = favMidEl.GetString() ?? "";
                                _ = ToggleFavByMidAsync(favMid);
                            }
                            break;
                        case "toggleFavAlbum":
                            if (r.TryGetProperty("albumMid", out var favAlEl))
                            {
                                var favAlMid = favAlEl.GetString() ?? "";
                                var favAlbum = qqAlbums.FirstOrDefault(a => a.AlbumMid == favAlMid);
                                if (favAlbum == null)
                                    favAlbum = qqSearchAlbums.FirstOrDefault(a => a.AlbumMid == favAlMid);
                                if (favAlbum == null)
                                    favAlbum = qqSingerAlbums.FirstOrDefault(a => a.AlbumMid == favAlMid);
                                if (favAlbum != null)
                                    _ = ToggleFavAlbumAsync(favAlbum);
                            }
                            break;
                        case "queueUp":
                        case "queueDown":
                            if (r.TryGetProperty("index", out var idxEl))
                            {
                                var idx = JsonToInt(idxEl);
                                if (action == "queueUp" && idx > 0 && idx < queueTracks.Count)
                                    queueTracks.Move(idx, idx - 1);
                                else if (action == "queueDown" && idx >= 0 && idx < queueTracks.Count - 1)
                                    queueTracks.Move(idx, idx + 1);
                            }
                            break;
                        case "queueDelete":
                            if (r.TryGetProperty("index", out var dIdx))
                            {
                                var delIdx = JsonToInt(dIdx);
                                if (delIdx >= 0 && delIdx < queueTracks.Count)
                                {
                                    queueTracks.RemoveAt(delIdx);
                                    if (currentQueueIndex >= delIdx && currentQueueIndex > 0)
                                        currentQueueIndex--;
                                }
                            }
                            break;
                        case "queuePlay":
                            if (r.TryGetProperty("index", out var qIdx))
                            {
                                var playIdx = JsonToInt(qIdx);
                                if (playIdx >= 0 && playIdx < queueTracks.Count)
                                {
                                    currentQueueIndex = playIdx;
                                    _ = PlayCurrentQueueAsync();
                                }
                            }
                            break;
                        case "back":
                            QqBackBtn_Click(null!, new RoutedEventArgs());
                            break;
                        // ---- HQPlayer 直接遥控（本地音源在 HQPlayer 里播放时也能用手机操作） ----
                        case "hqToggle":
                            _ = HqPlayToggleAsync();
                            break;
                        case "hqNext":
                            _ = Task.Run(() => { try { hqPlayer.Next(); } catch { } });
                            break;
                        case "hqPrev":
                            _ = Task.Run(() => { try { hqPlayer.Previous(); } catch { } });
                            break;
                        case "hqStop":
                            _ = Task.Run(() => { try { hqPlayer.Stop(); } catch { } });
                            break;
                        case "hqVolume":
                            if (r.TryGetProperty("value", out var volEl))
                            {
                                var volDb = double.NaN;
                                if (volEl.ValueKind == JsonValueKind.Number)
                                    volDb = volEl.GetDouble();
                                else if (!double.TryParse(volEl.GetString(), NumberStyles.Float,
                                             CultureInfo.InvariantCulture, out volDb))
                                    volDb = double.NaN;
                                if (!double.IsNaN(volDb)) ApplyHqVolume(volDb);
                            }
                            break;
                    }
                }
                catch (Exception ex)
                {
                    LogQqDebug("远控动作执行异常: " + ex.Message);
                }
            }));
        }

        private void StatsCheck_Changed(object sender, RoutedEventArgs e)
        {
            UpdateStatsVisibility();
            if (loaded) SaveSettings();
        }

        /// <summary>远控 JSON 里的整数：手机端一直发字符串，但标准 JSON 客户端会发数字，两种都收。</summary>
        private static int JsonToInt(JsonElement el)
        {
            if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var n)) return n;
            if (el.ValueKind == JsonValueKind.String && int.TryParse(el.GetString(), out var s)) return s;
            return -1;
        }

        private static long JsonToLong(JsonElement el)
        {
            if (el.ValueKind == JsonValueKind.Number && el.TryGetInt64(out var n)) return n;
            if (el.ValueKind == JsonValueKind.String && long.TryParse(el.GetString(), out var s)) return s;
            return -1;
        }

        private void UpdateStatsVisibility()
        {
            bool showMem = ShowMemCheck.IsChecked == true;
            bool showCpu = ShowCpuCheck.IsChecked == true;
            MemRow.Visibility = showMem ? Visibility.Visible : Visibility.Collapsed;
            CpuRow.Visibility = showCpu ? Visibility.Visible : Visibility.Collapsed;
            SystemStatsCard.Visibility = (showMem || showCpu)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        // ------------------------------------------------------------------
        // 播放控制
        // ------------------------------------------------------------------

        private async void Play_Click(object sender, RoutedEventArgs e)
        {
            if (UseHqOutput)
            {
                await HqPlayToggleAsync();
                return;
            }
            if (UseFoobarOutput)
            {
                await FbPlayToggleAsync();
                return;
            }
            if (systemPlayer.HasFile)
            {
                systemPlayer.Toggle();
                SyncPlayIcon();
            }
            else if (currentQueueIndex >= 0 && currentQueueIndex < queueTracks.Count)
            {
                // 恢复的队列/尚未加载的当前项：点击播放走队列（QQ 歌会自动下载后播放）
                _ = PlayCurrentQueueAsync();
            }
            else
            {
                SetPlaying(!isPlaying);
            }
        }

        private async Task HqPlayToggleAsync()
        {
            var status = await Task.Run(() => hqPlayer.GetStatus());
            if (status != null && status.State == 2)
            {
                hqPlayer.Pause();
                hqIsPlaying = false;
            }
            else if (status != null)
            {
                var ok = await Task.Run(() => hqPlayer.Play());
                if (ok)
                {
                    hqIsPlaying = true;
                    lastHqPoll = DateTime.MinValue;
                }
                else if (currentQueueIndex >= 0 && currentQueueIndex < queueTracks.Count)
                {
                    _ = PlayCurrentQueueAsync();
                }
            }
            else if (currentQueueIndex >= 0 && currentQueueIndex < queueTracks.Count)
            {
                _ = PlayCurrentQueueAsync();
            }
            SyncPlayIcon();
        }

        private void OverlayPlay_Click(object sender, RoutedEventArgs e)
        {
            Play_Click(sender, e);
        }

        private void SyncPlayIcon()
        {
            bool playing = NowPlaying;
            PlayBtn.Content = playing ? "\uE769" : "\uE768";
            OverlayPlayBtn.Content = playing ? "\uE769" : "\uE768";
        }

        private bool NowPlaying
        {
            get
            {
                if (UseHqOutput) return hqIsPlaying;
                if (UseFoobarOutput) return fbIsPlaying;
                return systemPlayer.HasFile ? systemPlayer.IsPlaying : isPlaying;
            }
        }

        private void SetPlaying(bool playing)
        {
            if (playing && activeLyricIndex < 0)
            {
                ResetPlayback();
            }
            isPlaying = playing;
            PlayBtn.Content = isPlaying ? "\uE769" : "\uE768";     // pause / play
            OverlayPlayBtn.Content = isPlaying ? "\uE769" : "\uE768";
            UpdateJumpButtons();
        }

        private async void Prev_Click(object sender, RoutedEventArgs e)
        {
            if (currentQueueIndex <= 0) return;
            // 上一首：切到前一项，缓存可能已清理，播放时自动重新下载
            lastPlayStart = DateTime.UtcNow;
            StopOutput();
            currentQueueIndex--;
            await PlayCurrentQueueAsync();
        }
        private async void Next_Click(object sender, RoutedEventArgs e)
        {
            if (queueTracks.Count == 0 || currentQueueIndex >= queueTracks.Count - 1)
            {
                if (playlistAutoExtend) await ExtendQueueAsync();
                if (currentQueueIndex >= queueTracks.Count - 1) return;
            }
            lastPlayStart = DateTime.UtcNow;
            StopOutput();
            await PlayNextQueueAsync();
        }
        private void HqToggle_Click(object sender, RoutedEventArgs e)
        {
            hqOn = !hqOn;
            HqToggle.Content = hqOn ? Lang.T("升频：开") : Lang.T("升频：关");
            HqToggle.Background = hqOn
                ? (Brush)FindResource("OkBrush")
                : (Brush)FindResource("TextDimBrush");
            if (!loaded) return;
            if (hqOn)
            {
                _ = TryConnectHqAsync();
            }
            else
            {
                hqPlayer.Disconnect();
                SetHqConnected(false);
            }
            SaveSettings();
        }

        // ------------------------------------------------------------------
        // 正在播放大窗口（点封面上滑）
        // ------------------------------------------------------------------

        private void OpenNowPlaying_Click(object sender, RoutedEventArgs e)
        {
            // WebView2 是独立 HWND（airspace），永远盖在 WPF 元素上面，
            // 打开覆盖层时先隐藏浏览器，避免网页挡住放大歌词页。
            Browser.Visibility = Visibility.Collapsed;
            NowPlayingOverlay.Visibility = Visibility.Visible;
            var trans = new TranslateTransform { Y = ActualHeight };
            NowPlayingOverlay.RenderTransform = trans;
            var anim = new DoubleAnimation(ActualHeight, 0, TimeSpan.FromMilliseconds(280))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            trans.BeginAnimation(TranslateTransform.YProperty, anim);
            // 淡入：内容与歌词
            NowPlayingOverlay.BeginAnimation(UIElement.OpacityProperty, null);
            NowPlayingOverlay.Opacity = 0;
            var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(300))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            NowPlayingOverlay.BeginAnimation(UIElement.OpacityProperty, fade);
            if (activeLyricIndex < 0)
            {
                SetActiveLyric(0, false);
            }
            // 等布局完成后再滚动到当前句（此时视口高度才有效），避免第一句贴在顶部
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                UpdateLyricSpacers();
                if (activeLyricIndex >= 0 && activeLyricIndex < lyricLines.Count)
                {
                    ScrollLyricToCenter(lyricLines[activeLyricIndex]);
                }
            }));
        }

        private void CloseNowPlaying_Click(object sender, RoutedEventArgs e)
        {
            var trans = NowPlayingOverlay.RenderTransform as TranslateTransform ?? new TranslateTransform();
            NowPlayingOverlay.RenderTransform = trans;
            var anim = new DoubleAnimation(0, ActualHeight, TimeSpan.FromMilliseconds(240))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            };
            anim.Completed += (s, a) =>
            {
                NowPlayingOverlay.Visibility = Visibility.Collapsed;
                // 恢复浏览器显示
                if (StreamPanel.Visibility == Visibility.Visible)
                {
                    Browser.Visibility = Visibility.Visible;
                }
            };
            trans.BeginAnimation(TranslateTransform.YProperty, anim);
            var fadeOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            };
            NowPlayingOverlay.BeginAnimation(UIElement.OpacityProperty, fadeOut);
        }

        // ------------------------------------------------------------------
        // 流媒体 / 内嵌浏览器
        // ------------------------------------------------------------------

        private async Task EnsureBrowserAsync()
        {
            try
            {
                await Browser.EnsureCoreWebView2Async();
                // 每次切到「流媒体」都会调到这里，重复注册会让同一次网页请求触发多次回调
                if (!browserHooked)
                {
                    Browser.CoreWebView2.WebResourceResponseReceived += OnWebResourceResponseReceived;
                    Browser.CoreWebView2.WebMessageReceived += OnWebMessageReceived;
                    browserHooked = true;
                }
                try
                {
                    var js = QqInjectScript;
                    if (!string.IsNullOrEmpty(js) && !browserScriptAdded)
                    {
                        browserScriptAdded = true;
                        await Browser.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(js);
                        // 对已加载的当前页面立即注入一次
                        try { await Browser.CoreWebView2.ExecuteScriptAsync(js); } catch { }
                    }
                }
                catch
                {
                    // 注入失败不阻塞浏览器
                }
                if (Browser.Source == null &&
                    Uri.TryCreate(UrlBox.Text.Trim(), UriKind.Absolute, out var uri))
                {
                    Browser.Source = uri;
                }
            }
            catch (Exception ex)
            {
                UrlBox.ToolTip = Lang.T("浏览器初始化失败：") + ex.Message;
            }
        }

        private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            try
            {
                var msg = e.TryGetWebMessageAsString();
                if (string.IsNullOrEmpty(msg)) return;
                using var doc = System.Text.Json.JsonDocument.Parse(msg);
                if (!doc.RootElement.TryGetProperty("type", out var typeEl)
                    || typeEl.GetString() != "qq-download")
                    return;
                // 只处理 QQ 域名页面发来的下载请求（自定义 URL 等其他站点不能触发下载）
                var sourceHost = Browser.Source?.Host ?? "";
                if (!sourceHost.EndsWith("qq.com", StringComparison.OrdinalIgnoreCase))
                    return;
                var songmid = doc.RootElement.TryGetProperty("songmid", out var midEl)
                    ? midEl.GetString() : null;
                if (string.IsNullOrEmpty(songmid)) return;
                var songname = doc.RootElement.TryGetProperty("songname", out var nameEl)
                    ? nameEl.GetString() : "";
                var singer = doc.RootElement.TryGetProperty("singer", out var singerEl)
                    ? singerEl.GetString() : "";
                LogQqDebug(string.Format(Lang.F("收到下载请求: {0} / {1} / {2}"), songmid, songname, singer));
                _ = HandleQqDownloadAsync(songmid, songname ?? "", singer ?? "");
            }
            catch
            {
                // 非 JSON / 解析失败忽略
            }
        }

        private async Task HandleQqDownloadAsync(string songmid, string songname, string singer)
        {
            try
            {
                LogQqDebug(string.Format(Lang.F("开始下载: {0} / {1} / {2}"), songmid, songname, singer));
                SetStatus("QQ 下载中..." + (string.IsNullOrEmpty(songname) ? "" : $"（{songname}）"));
                string cookieHeader = "";
                if (Browser.CoreWebView2 != null)
                {
                    var cookies = await Browser.CoreWebView2.CookieManager
                        .GetCookiesAsync("https://y.qq.com/");
                    cookieHeader = string.Join("; ", cookies.Select(c => $"{c.Name}={c.Value}"));
                }
                LogQqDebug(string.Format(Lang.F("Cookie 长度: {0}（内容不写入日志）"), cookieHeader.Length));
                var quality = QqQualityCombo?.SelectedIndex switch
                {
                    0 => "m4a",
                    1 => "128",
                    _ => "320"
                };
                LogQqDebug(string.Format(Lang.F("下载音质: {0}"), quality));
                var result = await qqDownloader.DownloadAsync(songmid, quality, cookieHeader);
                if (result == null)
                {
                    LogQqDebug(string.Format(Lang.F("下载失败: 无权限或接口返回为空 ({0})"), songmid));
                    SetStatus(Lang.T("下载失败：无权限或接口返回为空（可能需 VIP/付费）"));
                    return;
                }
                var dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    "AuralDesk", "downloads");
                Directory.CreateDirectory(dir);
                capturedSongCount++;
                var safeName = string.IsNullOrEmpty(songname)
                    ? $"QQ_{DateTime.Now:yyyyMMdd_HHmmss}_{capturedSongCount}"
                    : SanitizeFileName(songname);
                var file = Path.Combine(dir, $"{safeName}.{result.Ext}");
                await File.WriteAllBytesAsync(file, result.Data);
                LogQqDebug(string.Format(Lang.F("已保存: {0} ({1} 字节)"), file, result.Data.Length));
                SetStatus(string.Format(Lang.F("已保存：{0}（{1}MB）"), file, result.Data.Length / 1024 / 1024));

                if (UseHqOutput)
                {
                    if (!await Task.Run(() => hqPlayer.PlayFile(file)))
                    {
                        SetStatus(Lang.T("HQPlayer 播放失败：请确认 HQPlayer 已启动、输出设置正确"));
                        return;
                    }
                    hqIsPlaying = true;
                    hqPrevState = -1;
                    ResetHqTrackProgress();
                    lastHqPoll = DateTime.MinValue;
                    hqPlayRequestTime = DateTime.UtcNow;
                    hqAwaitStart = true;
                    isPlaying = true;
                    SyncPlayIcon();
                    var title = string.IsNullOrEmpty(songname)
                        ? Path.GetFileNameWithoutExtension(file)
                        : songname;
                    UpdateNowPlayingInfo(title, singer, QqSourcePrefix + quality.ToUpperInvariant());
                    ShowNoLyrics();
                    SetStatus(string.Format(Lang.F("HQPlayer 播放：{0}"), Path.GetFileName(file)));
                    AddToQueue(new QueueTrack
                    {
                        Title = title,
                        Singer = singer,
                        Source = QqSourcePrefix + quality.ToUpperInvariant(),
                        Path = file,
                        IsCurrent = true
                    });

                    if (settings.ResumeMode > 0)
                    {
                        settings.LastSongPath = file;
                        settings.LastSongTitle = title;
                        settings.LastSongSinger = singer;
                        settings.LastSongSource = QqSourcePrefix + quality.ToUpperInvariant();
                        settings.LastSongPosition = 0;
                        SaveSettings();
                    }
                }
                else if (UseFoobarOutput)
                {
                    if (await PlayViaFoobarAsync(file))
                    {
                        var title = string.IsNullOrEmpty(songname)
                            ? Path.GetFileNameWithoutExtension(file)
                            : songname;
                        isPlaying = true;
                        SyncPlayIcon();
                        UpdateNowPlayingInfo(title, singer, QqSourcePrefix + quality.ToUpperInvariant());
                        ShowNoLyrics();
                        SetStatus(string.Format(Lang.F("Foobar2000 播放：{0}"), Path.GetFileName(file)));
                        AddToQueue(new QueueTrack
                        {
                            Title = title,
                            Singer = singer,
                            Source = QqSourcePrefix + quality.ToUpperInvariant(),
                            Path = file,
                            IsCurrent = true
                        });
                    }
                }
                else if (OutputCombo.SelectedIndex == 0)
                {
                    systemPlayer.Play(file);
                    isPlaying = true;
                    SyncPlayIcon();
                    var title = string.IsNullOrEmpty(songname)
                        ? Path.GetFileNameWithoutExtension(file)
                        : songname;
                    UpdateNowPlayingInfo(title, singer, QqSourcePrefix + quality.ToUpperInvariant());
                    ShowNoLyrics();
                    SetStatus(string.Format(Lang.F("系统输出播放：{0}"), Path.GetFileName(file)));
                    AddToQueue(new QueueTrack
                    {
                        Title = title,
                        Singer = singer,
                        Source = QqSourcePrefix + quality.ToUpperInvariant(),
                        Path = file,
                        IsCurrent = true
                    });

                    if (settings.ResumeMode > 0)
                    {
                        settings.LastSongPath = file;
                        settings.LastSongTitle = title;
                        settings.LastSongSinger = singer;
                        settings.LastSongSource = QqSourcePrefix + quality.ToUpperInvariant();
                        settings.LastSongPosition = 0;
                        SaveSettings();
                    }
                }
            }
            catch (Exception ex)
            {
                LogQqDebug("下载异常: " + ex);
                SetStatus(Lang.T("下载失败：") + ex.Message);
            }
        }

        private static string SanitizeFileName(string name)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder();
            foreach (var ch in name)
            {
                sb.Append(invalid.Contains(ch) ? '_' : ch);
            }
            var s = sb.ToString().Trim();
            return string.IsNullOrEmpty(s) ? "QQ_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") : s;
        }

        private void ShowNoLyrics()
        {
            LyricList.Children.Clear();
            lyricEntries.Clear();
            lyricTimes.Clear();
            lyricLines.Clear();
            lyricTrans.Clear();
            lyricOriginalColors.Clear();
            lyricTransOriginalColors.Clear();
            activeLyricIndex = -1;
            var tb = new TextBlock
            {
                Text = "暂无歌词",
                FontSize = 15,
                Foreground = (Brush)FindResource("TextDimBrush"),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 24, 0, 0)
            };
            LyricList.Children.Add(tb);
        }

        private void UpdateNowPlayingInfo(string title, string singer, string source)
        {
            if (BottomTitleText != null) BottomTitleText.Text = title;
            if (BottomSingerText != null) BottomSingerText.Text = singer;
            if (BottomSourceText != null) BottomSourceText.Text = source;
            if (OverlayTitleText != null) OverlayTitleText.Text = title;
            if (OverlaySingerText != null) OverlaySingerText.Text = singer;
            if (OverlaySourceText != null) OverlaySourceText.Text = source;
        }

        private static void LogQqDebug(string message)
        {
            AppLog.Write(message);
        }

        private async void UrlOpen_Click(object sender, RoutedEventArgs e)
        {
            await NavigateAsync(UrlBox.Text.Trim());
        }

        private async void UrlBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                await NavigateAsync(UrlBox.Text.Trim());
            }
        }

        private async Task NavigateAsync(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return;
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                url = "https://" + url;
            }
            try
            {
                await Browser.EnsureCoreWebView2Async();
                Browser.Source = new Uri(url);
                UrlBox.Text = url;
            }
            catch (Exception ex)
            {
                UrlBox.ToolTip = Lang.T("打开失败：") + ex.Message;
            }
        }

        private async void UrlBack_Click(object sender, RoutedEventArgs e)
        {
            await Browser.EnsureCoreWebView2Async();
            if (Browser.CoreWebView2?.CanGoBack == true)
            {
                Browser.CoreWebView2.GoBack();
            }
        }

        private async void UrlForward_Click(object sender, RoutedEventArgs e)
        {
            await Browser.EnsureCoreWebView2Async();
            if (Browser.CoreWebView2?.CanGoForward == true)
            {
                Browser.CoreWebView2.GoForward();
            }
        }


        // ------------------------------------------------------------------
        // QQ 音乐音源捕获 / 解密 / 下载 / 播放
        // ------------------------------------------------------------------

        private void OnWebResourceResponseReceived(object? sender, CoreWebView2WebResourceResponseReceivedEventArgs e)
        {
            var uri = e.Request.Uri;
            // 拦截 QQ 音乐核心接口 musicu.fcg：歌单/搜索/播放信息都走它，
            // 从响应 JSON 提取歌曲列表（songmid/songname/singer），供浮动面板下载。
            bool isQqApi = uri.Contains("musics.fcg", StringComparison.OrdinalIgnoreCase)
                || uri.Contains("cgi-bin/musicu.fcg", StringComparison.OrdinalIgnoreCase)
                || uri.Contains("fcg_ucc_getcdinfo", StringComparison.OrdinalIgnoreCase)
                || uri.Contains("fcg_music_express", StringComparison.OrdinalIgnoreCase)
                || uri.Contains("fcg_getplayinfo", StringComparison.OrdinalIgnoreCase);
            if (isQqApi)
            {
                LogQqDebug("musicu.fcg URL: " + uri);
                _ = ParseMusicuResponseAsync(e);
                return;
            }
            if (!IsCapturableAudioUrl(uri)) return;
            // 去重：同一地址短时间内只处理一次（播放器可能发起多个分段请求）
            if (uri == lastCapturedUrl && (DateTime.UtcNow - lastCapturedTime).TotalSeconds < 15) return;
            lastCapturedUrl = uri;
            lastCapturedTime = DateTime.UtcNow;
            _ = HandleCapturedAudioAsync(uri);
        }

        private async Task ParseMusicuResponseAsync(CoreWebView2WebResourceResponseReceivedEventArgs e)
        {
            try
            {
                var stream = await e.Response.GetContentAsync();
                if (stream == null) return;
                using var reader = new StreamReader(stream, Encoding.UTF8);
                var text = await reader.ReadToEndAsync();
                if (string.IsNullOrWhiteSpace(text)) return;
                LogQqDebug("musicu.fcg 响应头: " + (text.Length > 300 ? text[..300] : text));

                using var doc = JsonDocument.Parse(text);
                var found = new List<QqSongInfo>();
                CollectSongs(doc.RootElement, found);
                LogQqDebug(string.Format(Lang.F("musicu.fcg 响应 {0} 字符，解析出 {1} 首"), text.Length, found.Count));
                if (found.Count == 0) return;

                lock (qqSongLock)
                {
                    foreach (var s in found)
                    {
                        if (!qqSongCache.Any(x => x.Songmid == s.Songmid))
                            qqSongCache.Add(s);
                    }
                    if (qqSongCache.Count > 200) qqSongCache.RemoveRange(0, qqSongCache.Count - 200);
                }

                // 推送最新歌曲列表给页面浮动面板
                var list = qqSongCache.Take(50).Select(s => new
                {
                    mid = s.Songmid,
                    name = s.Songname,
                    singer = s.Singer
                }).ToList();
                var json = JsonSerializer.Serialize(list);
                if (Browser.CoreWebView2 != null)
                {
                    await Browser.CoreWebView2.ExecuteScriptAsync($"window.adSetSongs && window.adSetSongs({json});");
                }
                _ = Dispatcher.BeginInvoke(() =>
                    SetStatus(string.Format(Lang.F("已识别 {0} 首歌曲（共 {1} 首缓存）"), found.Count, qqSongCache.Count)));
            }
            catch (Exception ex)
            {
                LogQqDebug("musicu.fcg 解析失败: " + ex.Message);
            }
        }

        private static void CollectSongs(JsonElement el, List<QqSongInfo> list)
        {
            switch (el.ValueKind)
            {
                case JsonValueKind.Object:
                    if (el.TryGetProperty("songmid", out var mid) && mid.ValueKind == JsonValueKind.String)
                    {
                        var songmid = mid.GetString();
                        if (!string.IsNullOrEmpty(songmid) && songmid.Length >= 8)
                        {
                            var name = "";
                            if (el.TryGetProperty("songname", out var nameEl) && nameEl.ValueKind == JsonValueKind.String)
                                name = nameEl.GetString() ?? "";
                            var singer = "";
                            if (el.TryGetProperty("singer", out var singerEl) && singerEl.ValueKind == JsonValueKind.Array)
                            {
                                var parts = new List<string>();
                                foreach (var s in singerEl.EnumerateArray())
                                {
                                    if (s.ValueKind == JsonValueKind.Object && s.TryGetProperty("name", out var n)
                                        && n.ValueKind == JsonValueKind.String)
                                        parts.Add(n.GetString() ?? "");
                                }
                                singer = string.Join(" & ", parts);
                            }
                            list.Add(new QqSongInfo { Songmid = songmid, Songname = name, Singer = singer });
                            return;
                        }
                    }
                    foreach (var prop in el.EnumerateObject())
                        CollectSongs(prop.Value, list);
                    break;
                case JsonValueKind.Array:
                    foreach (var item in el.EnumerateArray())
                        CollectSongs(item, list);
                    break;
            }
        }

        private static bool IsCapturableAudioUrl(string uri)
        {
            if (!Uri.TryCreate(uri, UriKind.Absolute, out var u)) return false;
            var host = u.Host.ToLowerInvariant();
            bool qqHost = host.EndsWith("stream.qqmusic.qq.com")
                || host.EndsWith("dl.stream.qqmusic.qq.com")
                || host.EndsWith("music.tc.qq.com")
                || host.Contains("qqmusic.qq.com");
            if (!qqHost) return false;
            var path = u.AbsolutePath.ToLowerInvariant();
            return path.EndsWith(".m4a") || path.EndsWith(".mp3") || path.EndsWith(".flac")
                || path.EndsWith(".ogg") || path.EndsWith(".mflac") || path.EndsWith(".mgg")
                || path.EndsWith(".qmc0") || path.EndsWith(".qmc3");
        }

        private async Task HandleCapturedAudioAsync(string uri)
        {
            try
            {
                SetStatus(Lang.T("捕获到 QQ 音乐音源，开始下载…"));
                byte[] bytes = await DownloadAudioAsync(uri);
                if (bytes.Length == 0)
                {
                    SetStatus(Lang.T("下载失败：响应为空"));
                    return;
                }
                string ext = DetectUrlExt(uri);
                byte[] outData = bytes;
                string outExt = ext;

                if (IsQmcExt(ext))
                {
                    var dec = QmcDecoder.Decrypt(bytes, ext);
                    if (dec == null)
                    {
                        SetStatus(Lang.T("解密失败：无法检测掩码（可能是新加密格式）"));
                        return;
                    }
                    outData = dec.Value.data;
                    outExt = dec.Value.ext;
                }
                else
                {
                    outExt = QmcDecoder.DetectRealExt(bytes, outExt);
                }

                var dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    "AuralDesk", "downloads");
                Directory.CreateDirectory(dir);
                capturedSongCount++;
                var file = Path.Combine(dir, $"QQ_{DateTime.Now:yyyyMMdd_HHmmss}_{capturedSongCount}.{outExt}");
                await File.WriteAllBytesAsync(file, outData);
                SetStatus(string.Format(Lang.F("已保存：{0}（{1}MB）"), file, (outData.Length + 512) / 1024 / 1024));

                if (UseHqOutput)
                {
                    if (await Task.Run(() => hqPlayer.PlayFile(file)))
                    {
                        hqIsPlaying = true;
                        hqPrevState = -1;
                        ResetHqTrackProgress();
                        lastHqPoll = DateTime.MinValue;
                        hqPlayRequestTime = DateTime.UtcNow;
                        hqAwaitStart = true;
                        isPlaying = true;
                        SyncPlayIcon();
                        SetStatus(string.Format(Lang.F("HQPlayer 播放：{0}"), Path.GetFileName(file)));
                    }
                    else
                    {
                        SetStatus(Lang.T("HQPlayer 播放失败：请确认 HQPlayer 已启动、输出设置正确"));
                    }
                }
                else if (UseFoobarOutput)
                {
                    await PlayViaFoobarAsync(file);
                }
                else if (OutputCombo.SelectedIndex == 0)
                {
                    systemPlayer.Play(file);
                    SyncPlayIcon();
                    SetStatus(string.Format(Lang.F("系统输出播放：{0}"), Path.GetFileName(file)));
                }
            }
            catch (Exception ex)
            {
                SetStatus(Lang.T("下载失败：") + ex.Message);
            }
        }

        private async Task<byte[]> DownloadAudioAsync(string uri)
        {
            if (Browser.CoreWebView2 != null)
            {
                var cookies = await Browser.CoreWebView2.CookieManager.GetCookiesAsync(uri);
                var cookieHeader = string.Join("; ", cookies.Select(c => $"{c.Name}={c.Value}"));
                using var req = new HttpRequestMessage(HttpMethod.Get, uri);
                if (!string.IsNullOrEmpty(cookieHeader))
                {
                    req.Headers.TryAddWithoutValidation("Cookie", cookieHeader);
                }
                req.Headers.Referrer = new Uri("https://y.qq.com/");
                req.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36");
                using var resp = await httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
                resp.EnsureSuccessStatusCode();
                return await resp.Content.ReadAsByteArrayAsync();
            }
            return await httpClient.GetByteArrayAsync(uri);
        }

        private static bool IsQmcExt(string ext) => ext switch
        {
            "mflac" or "mgg" or "qmc0" or "qmc3" or "qmcogg" or "qmcflac" or "bkcmp3" or "bkcflac" or "tkm" => true,
            _ => false
        };

        private static string DetectUrlExt(string uri)
        {
            if (!Uri.TryCreate(uri, UriKind.Absolute, out var u)) return "bin";
            var p = u.AbsolutePath;
            var dot = p.LastIndexOf('.');
            if (dot >= 0 && dot < p.Length - 1)
            {
                var e = p[(dot + 1)..].ToLowerInvariant();
                if (e.Length <= 5) return e;
            }
            return "bin";
        }

        private void SetStatus(string message)
        {
            if (StatusText != null)
            {
                StatusText.Text = message;
                StatusText.ToolTip = message;
            }
        }
        private async void UrlRefresh_Click(object sender, RoutedEventArgs e)
        {
            await Browser.EnsureCoreWebView2Async();
            Browser.CoreWebView2?.Reload();
        }

        // ------------------------------------------------------------------
        // 系统资源统计
        // ------------------------------------------------------------------

        private void UpdateStats(object? sender, EventArgs e)
        {
            try
            {
                var mse = new MemoryStatusEx();
                if (GlobalMemoryStatusEx(mse) && mse.ullTotalPhys > 0)
                {
                    long usedMb = (long)((mse.ullTotalPhys - mse.ullAvailPhys) / 1024 / 1024);
                    long totalMb = (long)(mse.ullTotalPhys / 1024 / 1024);
                    MemValue.Text = $"{usedMb:N0} / {totalMb:N0} MB";
                }

                if (GetSystemTimes(out var idle, out var kernel, out var user))
                {
                    ulong idleNow = ToTicks(idle);
                    ulong kernelNow = ToTicks(kernel);
                    ulong userNow = ToTicks(user);
                    if (!cpuBaselineReady)
                    {
                        // 首个样本只建立基线
                        lastIdleTicks = idleNow;
                        lastKernelTicks = kernelNow;
                        lastUserTicks = userNow;
                        cpuBaselineReady = true;
                        return;
                    }
                    ulong idleDelta = idleNow - lastIdleTicks;
                    ulong totalDelta = (kernelNow - lastKernelTicks) + (userNow - lastUserTicks);
                    lastIdleTicks = idleNow;
                    lastKernelTicks = kernelNow;
                    lastUserTicks = userNow;
                    if (totalDelta > 0)
                    {
                        // kernel 时间包含 idle，忙 = (kernel+user) - idle
                        // 用有符号浮点相减：多核/频率抖动时 idleDelta 可能略大于 totalDelta，
                        // ulong 直减会下溢成天文数字
                        double busy = (double)totalDelta - idleDelta;
                        double pct = Math.Clamp(busy / totalDelta * 100.0, 0.0, 100.0);
                        CpuValue.Text = $"{pct:F1}%";
                    }
                }
            }
            catch
            {
                // 统计失败不影响主流程
            }
        }

        private static ulong ToTicks(SystemTimes t) =>
            ((ulong)t.dwHighDateTime << 32) | t.dwLowDateTime;

        [StructLayout(LayoutKind.Sequential)]
        private struct SystemTimes
        {
            public uint dwLowDateTime;
            public uint dwHighDateTime;
        }

        [DllImport("kernel32.dll")]
        private static extern bool GetSystemTimes(
            out SystemTimes idleTime, out SystemTimes kernelTime, out SystemTimes userTime);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private sealed class MemoryStatusEx
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;

            public MemoryStatusEx()
            {
                dwLength = (uint)Marshal.SizeOf(typeof(MemoryStatusEx));
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx([In, Out] MemoryStatusEx lpBuffer);
        // ------------------------------------------------------------------
        // 全屏模式
        // ------------------------------------------------------------------

        private void FullScreen_Click(object sender, RoutedEventArgs e)
        {
            ToggleFullScreen();
        }

        private void ToggleFullScreen()
        {
            if (!isFullScreen)
            {
                prevWindowState = WindowState;
                prevWindowStyle = WindowStyle;
                prevResizeMode = ResizeMode;
                prevBounds = new Rect(Left, Top, Width, Height);
                WindowStyle = WindowStyle.None;
                ResizeMode = ResizeMode.NoResize;
                WindowState = WindowState.Maximized;
                isFullScreen = true;
                FullScreenBtn.Content = "\uE73F";
                FullScreenBtn.ToolTip = Lang.T("退出全屏");
            }
            else
            {
                if (prevWindowState == WindowState.Maximized)
                {
                    WindowStyle = prevWindowStyle;
                    ResizeMode = prevResizeMode;
                    WindowState = WindowState.Maximized;
                }
                else
                {
                    WindowStyle = prevWindowStyle;
                    ResizeMode = prevResizeMode;
                    WindowState = WindowState.Normal;
                    Left = prevBounds.Left;
                    Top = prevBounds.Top;
                    Width = prevBounds.Width;
                    Height = prevBounds.Height;
                }
                isFullScreen = false;
                FullScreenBtn.Content = "\uE740";
                FullScreenBtn.ToolTip = Lang.T("全屏");
            }
        }

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.F11)
            {
                ToggleFullScreen();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && isFullScreen)
            {
                ToggleFullScreen();
                e.Handled = true;
            }
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            EndPlaySession(false, waitForReport: true);
            try
            {
                if (settings.ResumeMode >= 2)
                {
                    settings.LastSongPosition = UseHqOutput
                        ? playbackPos.TotalSeconds
                        : (systemPlayer.HasFile ? systemPlayer.Position.TotalSeconds : playbackPos.TotalSeconds);
                    SaveSettings();
                    SaveQueueSnapshot(force: true); // 关闭前强制保存完整队列
                }
            }
            catch
            {
                // 忽略保存失败
            }
            // 关闭时停止 HQPlayer 播放并清空其播放列表（后台执行，最多等 3 秒）
            try
            {
                var stopTask = Task.Run(() =>
                {
                    try { if (hqPlayer.Connected) hqPlayer.Stop(); } catch { }
                    try { if (hqPlayer.Connected) hqPlayer.ClearPlaylist(); } catch { }
                });
                stopTask.Wait(TimeSpan.FromSeconds(3));
            }
            catch
            {
                // 关闭不因 HQPlayer 阻塞
            }
            remoteControl.Stop();
            qqSidecar.Stop();
            base.OnClosing(e);
        }

        // ------------------------------------------------------------------
        // QQ 音乐（本地 sidecar API）
        // ------------------------------------------------------------------

        private async Task EnterQqViewAsync()
        {
            if (!qqSidecar.Available)
            {
                SetQqStatus(false, qqSidecar.Error ?? "QQ 音乐组件不可用");
                return;
            }
            SetQqStatus(false, Lang.T("QQ 音乐组件启动中…"));
            if (!await qqSidecar.EnsureStartedAsync())
            {
                SetQqStatus(false, qqSidecar.Error ?? "QQ 音乐组件启动失败");
                return;
            }
            if (qqApi.IsLoggedIn)
            {
                SetQqLoggedIn();
                // 每次启动首次进入流媒体都回到首页（避免停留在上次的收藏/歌单列表）
                if (!qqViewEnteredOnce || qqSongs.Count == 0)
                {
                    qqViewEnteredOnce = true;
                    await ShowQqHomeAsync();
                }
            }
            else
            {
                SetQqLoggedOut();
                QqEmptyHint.Text = Lang.T("未登录，登录后即可查看收藏、歌单与推荐");
                QqEmptyHint.Visibility = Visibility.Visible;
            }
        }

        private void SetQqStatus(bool ok, string text)
        {
            QqStatusDot.Fill = ok
                ? (Brush)FindResource("OkBrush")
                : (Brush)FindResource("WarnBrush");
            QqStatusText.Text = text;
        }

        private void SetQqLoggedIn()
        {
            QqLoginBtn.Visibility = Visibility.Collapsed;
            QqLogoutBtn.Visibility = Visibility.Visible;
            SetQqStatus(true, string.Format(Lang.F("已登录（{0}）"), qqApi.Uin));
            _ = LoadQqNicknameAsync();
            _ = RefreshFavSetAsync();
            _ = RefreshFavAlbumsSetAsync();
        }

        private void SetQqLoggedOut()
        {
            QqLoginBtn.Visibility = Visibility.Visible;
            QqLogoutBtn.Visibility = Visibility.Collapsed;
            SetQqStatus(false, Lang.T("未登录，点击右上角扫码登录"));
        }

        private async Task LoadQqNicknameAsync()
        {
            try
            {
                var name = await qqApi.GetNicknameAsync();
                if (!string.IsNullOrEmpty(name))
                {
                    SetQqStatus(true, string.Format(Lang.F("已登录：{0}"), name));
                    QqStatusText.ToolTip = $"uin: {qqApi.Uin}";
                }
            }
            catch
            {
                // 昵称拿不到不影响使用
            }
        }

        private async Task RestoreLoginStateAsync()
        {
            if (!qqSidecar.Available)
                return;
            await qqSidecar.EnsureStartedAsync();
            await qqApi.TryRefreshAsync();
            if (qqApi.IsLoggedIn)
                SetQqLoggedIn();
        }

        private async void QqLogin_Click(object sender, RoutedEventArgs e)
        {
            ApplyQrLoginType();
            if (!qqSidecar.Available)
            {
                SetQqStatus(false, qqSidecar.Error ?? "QQ 音乐组件不可用");
                return;
            }
            if (!await qqSidecar.EnsureStartedAsync())
            {
                SetQqStatus(false, qqSidecar.Error ?? "启动失败");
                return;
            }
            try
            {
                var qr = await qqApi.GetQrCodeAsync();
                if (qr == null)
                {
                    SetQqStatus(false, Lang.T("获取二维码失败"));
                    return;
                }
                var (identifier, imgDataUrl) = qr.Value;
                var comma = imgDataUrl.IndexOf(',');
                if (comma < 0)
                {
                    SetQqStatus(false, Lang.T("二维码数据异常"));
                    return;
                }
                var base64 = imgDataUrl[(comma + 1)..];
                using var ms = new MemoryStream(Convert.FromBase64String(base64));
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = ms;
                bmp.EndInit();
                bmp.Freeze();
                QrImage.Source = bmp;
                QrStatusText.Text = qqApi.QrLoginType == "wx" ? Lang.T("请用微信扫码") : Lang.T("请用 QQ 手机版扫码");
                QrOverlay.Visibility = Visibility.Visible;
                _ = PollQrAsync(identifier);
            }
            catch (Exception ex)
            {
                SetQqStatus(false, Lang.T("获取二维码失败：") + ex.Message);
            }
        }

        /// <summary>应用当前二维码登录方式（QQ/微信）并更新弹窗标题。</summary>
        private void ApplyQrLoginType()
        {
            qqApi.QrLoginType = QrTypeWx.IsChecked == true ? "wx" : "qq";
            QrTitleText.Text = qqApi.QrLoginType == "wx" ? Lang.T("微信扫码登录") : Lang.T("QQ 扫码登录");
        }

        /// <summary>登录弹窗内切换 QQ/微信：若弹窗已打开则立即重新获取对应二维码。</summary>
        private async void QrType_Changed(object sender, RoutedEventArgs e)
        {
            if (!loaded) return;
            ApplyQrLoginType();
            if (QrOverlay.Visibility != Visibility.Visible)
                return;
            QrStatusText.Text = Lang.T("正在获取二维码…");
            try
            {
                var qr = await qqApi.GetQrCodeAsync();
                if (qr == null)
                {
                    QrStatusText.Text = Lang.T("获取二维码失败");
                    return;
                }
                var (identifier, imgDataUrl) = qr.Value;
                var comma = imgDataUrl.IndexOf(',');
                if (comma < 0)
                {
                    QrStatusText.Text = Lang.T("二维码数据异常");
                    return;
                }
                var base64 = imgDataUrl[(comma + 1)..];
                using var ms = new MemoryStream(Convert.FromBase64String(base64));
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = ms;
                bmp.EndInit();
                bmp.Freeze();
                QrImage.Source = bmp;
                QrStatusText.Text = qqApi.QrLoginType == "wx" ? Lang.T("请用微信扫码") : Lang.T("请用 QQ 手机版扫码");
                _ = PollQrAsync(identifier);
            }
            catch (Exception ex)
            {
                QrStatusText.Text = Lang.T("获取二维码失败：") + ex.Message;
            }
        }

        private async Task PollQrAsync(string identifier)
        {
            if (qrPolling)
                return;
            qrPolling = true;
            try
            {
                while (QrOverlay.Visibility == Visibility.Visible)
                {
                    await Task.Delay(2000);
                    try
                    {
                        var (ev, cred) = await qqApi.CheckQrStatusAsync(identifier);
                        switch (ev)
                        {
                            case 1:
                                QrStatusText.Text = Lang.T("等待扫码…");
                                break;
                            case 2:
                                QrStatusText.Text = Lang.T("已扫码，请在手机上确认");
                                break;
                            case 3:
                                QrStatusText.Text = Lang.T("二维码已过期，请取消后重新获取");
                                break;
                            case 4:
                                QrStatusText.Text = Lang.T("已拒绝，请取消后重新获取");
                                break;
                            case 0:
                                QrStatusText.Text = Lang.T("登录成功！");
                                if (cred != null && qqApi.ApplyCredentialJson(cred))
                                {
                                    QrOverlay.Visibility = Visibility.Collapsed;
                                    SetQqLoggedIn();
                                    await LoadQqNicknameAsync();
                                    if (qqSongs.Count == 0)
                                        await LoadQqTabAsync(reset: true);
                                    return;
                                }
                                QrStatusText.Text = Lang.T("登录失败：凭证解析异常");
                                break;
                        }
                    }
                    catch (Exception ex)
                    {
                        QrStatusText.Text = Lang.T("轮询异常：") + ex.Message;
                    }
                }
            }
            finally
            {
                qrPolling = false;
            }
        }

        private void QrCancel_Click(object sender, RoutedEventArgs e)
        {
            QrOverlay.Visibility = Visibility.Collapsed;
        }

        private void QqLogout_Click(object sender, RoutedEventArgs e)
        {
            qqApi.ClearCredential();
            qqSongs.Clear();
            qqShownMids.Clear();
            qqPlaylists.Clear();
            QqEmptyHint.Visibility = Visibility.Collapsed;
            SetQqLoggedOut();
        }

        private async void QqRefresh_Click(object sender, RoutedEventArgs e)
        {
            if (!qqSidecar.Available)
            {
                SetQqStatus(false, qqSidecar.Error ?? "组件不可用");
                return;
            }
            if (!await qqSidecar.EnsureStartedAsync())
            {
                SetQqStatus(false, qqSidecar.Error ?? "启动失败");
                return;
            }
            if (qqApi.IsLoggedIn)
            {
                await qqApi.TryRefreshAsync();
                SetQqLoggedIn();
                qqSongs.Clear();
                await LoadQqTabAsync(reset: true);
            }
            else
            {
                SetQqLoggedOut();
            }
        }

        private async Task ShowQqHomeAsync()
        {
            if (qqHomeCards.Count == 0)
                await LoadQqHomeAsync();
            QqHomeScroller.Visibility = Visibility.Visible;
            QqSongScroller.Visibility = Visibility.Collapsed;
            QqPlaylistScroller.Visibility = Visibility.Collapsed;
            QqListTitle.Text = Lang.T("主页");
            QqListCountText.Text = "";
            QqHomeBtn.Visibility = Visibility.Collapsed;
            UpdateRandomPlayVisibility();
        }

        private Task LoadQqHomeAsync()
        {
            qqHomeCards.Clear();
            qqHomeCards.Add(new QqHomeCard
            {
                Icon = "\uE8B7",
                Title = "猜你喜欢·沉浸刷歌",
                Sub = "无限推荐，刷不完的歌",
                Type = "infinite"
            });
            qqHomeCards.Add(new QqHomeCard
            {
                Icon = "\uE81C",
                Title = "每日30首",
                Sub = "为你甄选今日 30 首",
                Type = "daily30"
            });
            qqHomeCards.Add(new QqHomeCard
            {
                Icon = "\uE734",
                Title = "我的收藏",
                Sub = "收藏的歌曲",
                Type = "fav"
            });
            qqHomeCards.Add(new QqHomeCard
            {
                Icon = "\uE8B9",
                Title = "收藏的专辑",
                Sub = "收藏列表中的专辑",
                Type = "favalbums"
            });
            qqHomeCards.Add(new QqHomeCard
            {
                Icon = "\uE8A1",
                Title = "账户下的歌单",
                Sub = "创建与收藏的歌单",
                Type = "songlists"
            });
            return Task.CompletedTask;
        }

        private void QqHome_Click(object sender, RoutedEventArgs e)
        {
            _ = ShowQqHomeAsync();
        }

        /// <summary>常驻返回：回到进入当前二级页面之前的视图。</summary>
        private void QqBackBtn_Click(object sender, RoutedEventArgs e)
        {
            QqSearchOverlay.Visibility = Visibility.Collapsed;
            QqSingerView.Visibility = Visibility.Collapsed;
            QqSongScroller.Visibility = Visibility.Collapsed;
            QqPlaylistScroller.Visibility = Visibility.Collapsed;
            QqAlbumScroller.Visibility = Visibility.Collapsed;
            QqHomeScroller.Visibility = Visibility.Collapsed;
            switch (qqBackTarget)
            {
                case "playlists":
                    QqPlaylistScroller.Visibility = Visibility.Visible;
                    qqBackTarget = "home"; // 歌单列表的上一级是主页
                    qqTab = "playlists";
                    QqListTitle.Text = Lang.T("我的歌单");
                    QqListCountText.Text = "";
                    if (qqPlaylists.Count == 0)
                        _ = LoadQqPlaylistsAsync();
                    break;
                case "favalbums":
                    QqAlbumScroller.Visibility = Visibility.Visible;
                    qqBackTarget = "home"; // 收藏专辑列表的上一级是主页
                    QqListTitle.Text = Lang.T("收藏的专辑");
                    QqListCountText.Text = qqAlbums.Count > 0
                        ? string.Format(Lang.F("{0} 张专辑"), qqAlbums.Count)
                        : "";
                    if (qqAlbums.Count == 0)
                        _ = LoadQqFavAlbumsAsync();
                    break;
                case "singer":
                    QqSingerView.Visibility = Visibility.Visible;
                    qqBackTarget = "search"; // 歌手页的上一级是搜索
                    if (currentSingerTab == "songs" && qqSingerSongs.Count == 0)
                        _ = LoadSingerSongsAsync(reset: true);
                    else if (currentSingerTab != "songs" && qqSingerAlbums.Count == 0)
                        _ = LoadSingerAlbumsAsync(reset: true);
                    break;
                case "search":
                    QqSearchOverlay.Visibility = Visibility.Visible;
                    qqBackTarget = "home"; // 搜索的上一级是主页；再返回时退出搜索
                    break;
                default:
                    _ = ShowQqHomeAsync();
                    break;
            }
            UpdateRandomPlayVisibility();
        }

        private async void QqHomeCard_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not QqHomeCard card) return;
            qqBackTarget = "home";
            QqHomeScroller.Visibility = Visibility.Collapsed;
            QqHomeBtn.Visibility = Visibility.Visible;
            switch (card.Type)
            {
                case "infinite":
                    QqPlaylistScroller.Visibility = Visibility.Collapsed;
                    QqSongScroller.Visibility = Visibility.Visible;
                    QqBackToPlaylists.Visibility = Visibility.Collapsed;
                    await EnterRadarModeAsync();
                    break;
                case "daily30":
                    QqPlaylistScroller.Visibility = Visibility.Collapsed;
                    QqSongScroller.Visibility = Visibility.Visible;
                    QqBackToPlaylists.Visibility = Visibility.Collapsed;
                    await LoadDaily30Async();
                    break;
                case "fav":
                    QqPlaylistScroller.Visibility = Visibility.Collapsed;
                    QqSongScroller.Visibility = Visibility.Visible;
                    QqBackToPlaylists.Visibility = Visibility.Collapsed;
                    qqTab = "fav";
                    qqSongs.Clear();
                    qqShownMids.Clear();
                    QqEmptyHint.Visibility = Visibility.Collapsed;
                    await LoadQqFavAsync(reset: true);
                    break;
                case "favalbums":
                    QqPlaylistScroller.Visibility = Visibility.Collapsed;
                    QqSongScroller.Visibility = Visibility.Collapsed;
                    QqAlbumScroller.Visibility = Visibility.Visible;
                    QqBackToPlaylists.Visibility = Visibility.Collapsed;
                    QqListTitle.Text = Lang.T("收藏的专辑");
                    QqListCountText.Text = "";
                    await LoadQqFavAlbumsAsync();
                    break;
                case "songlists":
                    qqTab = "playlists";
                    QqSongScroller.Visibility = Visibility.Collapsed;
                    qqSongs.Clear();
                    QqEmptyHint.Visibility = Visibility.Collapsed;
                    await LoadQqPlaylistsAsync();
                    break;
            }
            UpdateRandomPlayVisibility();
        }

        // ---------------- 猜你喜欢·沉浸刷歌 / 每日30首 ----------------

        /// <summary>进入沉浸刷歌模式：清空列表，循环拉取猜你喜欢持续加载。</summary>
        private async Task EnterRadarModeAsync()
        {
            qqListGeneration++;
            qqTab = "radar";
            radarHasMore = true;
            radarLoading = false;
            qqSongs.Clear();
            qqSongsFull.Clear();
            qqShownMids.Clear();
            QqFilterBox.Text = "";
            QqEmptyHint.Visibility = Visibility.Collapsed;
            QqListTitle.Text = Lang.T("猜你喜欢·沉浸刷歌");
            QqListCountText.Text = "";
            await LoadMoreRadarAsync();
        }

        /// <summary>拉取猜你喜欢下一批（账户个性化，每批 5 首）并追加到歌曲列表。</summary>
        private async Task LoadMoreRadarAsync()
        {
            if (radarLoading) return;
            radarLoading = true;
            var gen = qqListGeneration;
            try
            {
                var data = await qqApi.GetGuessRecommendAsync();
                if (gen != qqListGeneration || qqTab != "radar") return;
                var songs = QqApiClient.ParseSongs(data);
                var added = AppendQqSongsToModel(songs, reset: false);
                QqListCountText.Text = string.Format(Lang.F("已加载 {0} 首"), qqSongsFull.Count);
                radarHasMore = songs.Count > 0;
                LogQqDebug(string.Format(Lang.F("猜你喜欢沉浸刷歌：新增 {0} 首，共 {1} 首"), added, qqSongsFull.Count));
            }
            catch (Exception ex)
            {
                if (gen == qqListGeneration && qqTab == "radar")
                    SetQqStatus(false, Lang.T("加载沉浸刷歌失败：") + ex.Message);
            }
            finally
            {
                radarLoading = false;
            }
        }

        /// <summary>加载每日 30 首：调用账号专属系统歌单接口（dirid=202），任何登录账号通用。</summary>
        private async Task LoadDaily30Async()
        {
            qqListGeneration++;
            qqTab = "daily30";
            qqSongs.Clear();
            qqSongsFull.Clear();
            qqShownMids.Clear();
            QqFilterBox.Text = "";
            QqEmptyHint.Visibility = Visibility.Collapsed;
            QqListTitle.Text = Lang.T("每日30首");
            QqListCountText.Text = Lang.T("正在加载…");
            try
            {
                var euin = qqApi.EncryptUin;
                if (string.IsNullOrEmpty(euin))
                {
                    SetQqStatus(false, Lang.T("未登录，无法获取每日30首"));
                    QqListCountText.Text = Lang.T("0 首");
                    return;
                }
                var data = await qqApi.GetDaily30Async(euin);
                AppendQqSongsToModel(QqApiClient.ParseSongs(data), reset: true);
            }
            catch (Exception ex)
            {
                SetQqStatus(false, Lang.T("加载每日30首失败：") + ex.Message);
            }
            QqListCountText.Text = string.Format(Lang.F("{0} 首"), qqSongsFull.Count);
            if (qqSongsFull.Count == 0)
            {
                QqEmptyHint.Text = Lang.T("暂无推荐");
                QqEmptyHint.Visibility = Visibility.Visible;
            }
        }

        /// <summary>随机播放按钮：仅打开歌曲列表时可见；按下即随机打乱当前列表后播放。</summary>
        private async void RandomPlay_Click(object sender, RoutedEventArgs e)
        {
            if (qqSongs.Count == 0 && qqSongsFull.Count == 0) return;
            lastPlayStart = DateTime.UtcNow;
            StopOutput();
            List<QqSongItem> list;
            if (qqTab == "radar" || qqTab == "daily30")
            {
                // 动态/每日列表使用完整未过滤列表，避免开着搜索过滤时漏掉其余曲目
                list = qqSongsFull.Count > 0 ? qqSongsFull.ToList() : qqSongs.ToList();
            }
            else
            {
                SetStatus(Lang.T("正在加载整个歌单…"));
                list = await LoadEntireQqListAsync();
                if (list.Count == 0)
                {
                    SetStatus(Lang.T("歌单为空"));
                    return;
                }
            }
            Shuffle(list);
            queueTracks.Clear();
            foreach (var s in list)
                queueTracks.Add(MakeQqTrack(s));
            ApplyFavStateToLists();
            currentQueueIndex = 0;
            UpdateQueueEmptyHint();
            await PlayCurrentQueueAsync();
            SetStatus(string.Format(Lang.F("随机播放（{0} 首）"), queueTracks.Count));
        }

        /// <summary>随机播放按钮仅在歌曲列表视图下显示。</summary>
        private void UpdateRandomPlayVisibility()
        {
            RandomPlayBtn.Visibility = QqSongScroller.Visibility == Visibility.Visible
                ? Visibility.Visible
                : Visibility.Collapsed;
            // 无限推荐是持续推荐流，随机打乱没有意义，禁用
            RandomPlayBtn.IsEnabled = qqTab != "radar";
        }

        // ---------------- URL 打开 ----------------

        private void QqUrl_Click(object sender, RoutedEventArgs e)
        {
            QqUrlBox.Text = "";
            QqUrlOverlay.Visibility = Visibility.Visible;
            QqUrlBox.Focus();
        }

        private void QqUrlClose_Click(object sender, RoutedEventArgs e)
        {
            QqUrlOverlay.Visibility = Visibility.Collapsed;
        }

        private void QqUrlBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
                _ = OpenQqUrlAsync();
        }

        private async void QqUrlGo_Click(object sender, RoutedEventArgs e)
        {
            await OpenQqUrlAsync();
        }

        private async Task OpenQqUrlAsync()
        {
            var url = QqUrlBox.Text.Trim();
            if (string.IsNullOrEmpty(url)) return;
            QqUrlOverlay.Visibility = Visibility.Collapsed;

            // 短链/分享链接：跟随跳转拿最终地址
            if (url.Contains("fcgi-bin/u?") || url.Contains("c6.y.qq.com") || url.Contains("u.y.qq.com"))
            {
                try
                {
                    using var hc = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
                    hc.DefaultRequestHeaders.UserAgent.ParseAdd(
                        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
                        "(KHTML, like Gecko) Chrome/120.0 Safari/537.36");
                    using var resp = await hc.GetAsync(url);
                    url = resp.RequestMessage?.RequestUri?.ToString() ?? url;
                }
                catch { }
            }

            // 歌曲链接优先（分享短链跳转后通常是 songDetail/{mid} 或带 songmid= 参数）
            var songMid = "";
            var mSongDetail = Regex.Match(url, @"songDetail/([0-9A-Za-z]+)", RegexOptions.IgnoreCase);
            if (mSongDetail.Success) songMid = mSongDetail.Groups[1].Value;
            if (songMid.Length == 0)
            {
                var mSongMid = Regex.Match(url, @"[?&]songmid=([0-9A-Za-z]+)", RegexOptions.IgnoreCase);
                if (mSongMid.Success) songMid = mSongMid.Groups[1].Value;
            }
            if (songMid.Length > 0)
            {
                var data = await qqApi.SearchAsync(songMid, 1, 10);
                var songs = QqApiClient.ParseSongs(data);
                var hit = songs.FirstOrDefault(s => s.Mid == songMid) ?? songs.FirstOrDefault();
                if (hit != null)
                {
                    qqSongs.Clear();
                    qqSongs.Add(hit);
                    qqPage = 1;
                    qqHasMore = false;
                    QqHomeScroller.Visibility = Visibility.Collapsed;
                    QqSongScroller.Visibility = Visibility.Visible;
                    QqHomeBtn.Visibility = Visibility.Visible;
                    QqListTitle.Text = hit.Title;
                    QqListCountText.Text = Lang.T("1 首");
                    UpdateRandomPlayVisibility();
                }
                return;
            }

            // 歌单：playlist/123、playlist.html?...&id=123、分享链接 ...&id=123 都认
            var pid = 0L;
            var mIdQuery = Regex.Match(url, @"[?&](?:id|playlistid|songlistid|disstid)=(\d+)",
                RegexOptions.IgnoreCase);
            if (mIdQuery.Success)
                long.TryParse(mIdQuery.Groups[1].Value, out pid);
            if (pid <= 0)
            {
                var mPlaylist = Regex.Match(url, @"(?:playlist|songlist)/(\d+)", RegexOptions.IgnoreCase);
                if (mPlaylist.Success) long.TryParse(mPlaylist.Groups[1].Value, out pid);
            }
            if (pid > 0)
            {
                qqBackTarget = "home";
                qqTab = "playlists";
                currentPlaylistId = pid;
                currentPlaylistName = "链接歌单";
                qqSongs.Clear();
                QqHomeScroller.Visibility = Visibility.Collapsed;
                QqSongScroller.Visibility = Visibility.Visible;
                QqHomeBtn.Visibility = Visibility.Visible;
                QqEmptyHint.Visibility = Visibility.Collapsed;
                await LoadQqPlaylistSongsAsync(reset: true);
                UpdateRandomPlayVisibility();
                return;
            }

            if (long.TryParse(url, out var pid2))
            {
                qqTab = "playlists";
                currentPlaylistId = pid2;
                currentPlaylistName = "链接歌单";
                qqSongs.Clear();
                QqHomeScroller.Visibility = Visibility.Collapsed;
                QqSongScroller.Visibility = Visibility.Visible;
                QqHomeBtn.Visibility = Visibility.Visible;
                QqEmptyHint.Visibility = Visibility.Collapsed;
                await LoadQqPlaylistSongsAsync(reset: true);
                UpdateRandomPlayVisibility();
                return;
            }
            SetStatus(Lang.T("无法识别的链接"));
        }
        private async void QqTab_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not string tag)
                return;
            qqTab = tag;
            currentPlaylistId = 0;
            QqBackToPlaylists.Visibility = Visibility.Collapsed;
            QqSearchRow.Visibility = tag == "search" ? Visibility.Visible : Visibility.Collapsed;
            QqPlaylistScroller.Visibility = Visibility.Collapsed;
            QqSongScroller.Visibility = Visibility.Visible;
            qqSongs.Clear();
            qqShownMids.Clear();
            QqEmptyHint.Visibility = Visibility.Collapsed;
            await LoadQqTabAsync(reset: true);
        }

        private async Task LoadQqTabAsync(bool reset)
        {
            if (reset)
                qqShownMids.Clear();
            if (!qqApi.IsLoggedIn && qqTab != "search")
            {
                QqEmptyHint.Text = Lang.T("未登录，请先扫码登录");
                QqEmptyHint.Visibility = Visibility.Visible;
                SetQqLoggedOut();
                return;
            }
            QqEmptyHint.Visibility = Visibility.Collapsed;
            switch (qqTab)
            {
                case "fav":
                    await LoadQqFavAsync(reset);
                    break;
                case "playlists":
                    await LoadQqPlaylistsAsync();
                    break;
            }
            UpdateRandomPlayVisibility();
        }

        private async Task LoadQqFavAsync(bool reset)
        {
            if (qqLoading)
                return;
            qqLoading = true;
            if (reset) qqListGeneration++;
            var gen = qqListGeneration;
            try
            {
                var page = reset ? 1 : qqPage + 1;
                var data = await qqApi.GetFavSongsAsync(page, 30);
                if (gen != qqListGeneration || qqTab != "fav")
                    return;
                var songs = QqApiClient.ParseSongs(data);
                UpdateQqListCount(data);
                foreach (var song in songs)
                {
                    // 收藏列表里的歌必然是已收藏：先补进集合，避免集合同步前红心显示成空心
                    song.IsFav = true;
                    favMidSet.Add(song.Mid);
                }
                if (reset) QqFilterBox.Text = "";
                var added = AppendQqSongsToModel(songs, reset);
                qqPage = page;
                var total = GetQqTotal(data);
                qqHasMore = songs.Count > 0 && (QqApiClient.HasMore(data) ||
                    (total > 0 ? qqShownMids.Count < total : (added > 0 && songs.Count >= 30)));
                QqListTitle.Text = Lang.T("我的收藏");
                if (qqSongsFull.Count == 0)
                {
                    QqEmptyHint.Text = Lang.T("收藏列表为空");
                    QqEmptyHint.Visibility = Visibility.Visible;
                }
            }
            catch (Exception ex)
            {
                SetQqStatus(false, Lang.T("加载收藏失败：") + ex.Message);
            }
            finally
            {
                qqLoading = false;
            }
            if (reset && qqHasMore && gen == qqListGeneration && qqTab == "fav")
                _ = PreloadRemainingQqSongsAsync(gen, "fav", 0);
        }

        private async Task LoadQqPlaylistsAsync()
        {
            try
            {
                var data = await qqApi.GetCreatedSonglistsAsync();
                var list = QqApiClient.ParsePlaylists(data);
                qqPlaylists.Clear();
                foreach (var playlist in list)
                    qqPlaylists.Add(playlist);
                QqListTitle.Text = Lang.T("我的歌单");
                // 歌单列表是二级页面：必须收起主页/专辑/歌手/搜索层，
                // 否则各 ScrollViewer 同处一个 Grid 会叠在一起（远控「账户下的歌单」尤为明显）
                QqHomeScroller.Visibility = Visibility.Collapsed;
                QqAlbumScroller.Visibility = Visibility.Collapsed;
                QqSingerView.Visibility = Visibility.Collapsed;
                QqSearchOverlay.Visibility = Visibility.Collapsed;
                QqBackToPlaylists.Visibility = Visibility.Collapsed;
                QqPlaylistScroller.Visibility = Visibility.Visible;
                QqSongScroller.Visibility = Visibility.Collapsed;
                qqTab = "playlists";
                qqBackTarget = "home";
                if (list.Count == 0)
                {
                    QqEmptyHint.Text = Lang.T("还没有创建过歌单");
                    QqEmptyHint.Visibility = Visibility.Visible;
                }
                UpdateRandomPlayVisibility();
            }
            catch (Exception ex)
            {
                SetQqStatus(false, Lang.T("加载歌单失败：") + ex.Message);
            }
        }

        private async void QqPlaylist_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not QqPlaylistItem playlist)
                return;
            qqBackTarget = "playlists";
            // 必须同步 qqTab，否则后台"完整加载整个歌单"会按残留的 tab 拉错歌单
            qqTab = "playlists";
            currentPlaylistId = playlist.Id;
            currentPlaylistName = playlist.Name;
            QqPlaylistScroller.Visibility = Visibility.Collapsed;
            QqSongScroller.Visibility = Visibility.Visible;
            QqBackToPlaylists.Visibility = Visibility.Visible;
            qqSongs.Clear();
            QqEmptyHint.Visibility = Visibility.Collapsed;
            await LoadQqPlaylistSongsAsync(reset: true);
            UpdateRandomPlayVisibility();
        }

        private async Task LoadQqPlaylistSongsAsync(bool reset)
        {
            if (currentPlaylistId <= 0 || qqLoading)
                return;
            qqLoading = true;
            if (reset) qqListGeneration++;
            var gen = qqListGeneration;
            var targetPlaylistId = currentPlaylistId;
            try
            {
                var page = reset ? 1 : qqPage + 1;
                var data = await qqApi.GetSonglistDetailAsync(targetPlaylistId, page, 30);
                if (gen != qqListGeneration || qqTab != "playlists" || currentPlaylistId != targetPlaylistId)
                    return;
                var songs = QqApiClient.ParseSongs(data);
                UpdateQqListCount(data);
                if (reset) QqFilterBox.Text = "";
                var added = AppendQqSongsToModel(songs, reset);
                qqPage = page;
                var total = GetQqTotal(data);
                qqHasMore = songs.Count > 0 && (QqApiClient.HasMore(data) ||
                    (total > 0 ? qqShownMids.Count < total : (added > 0 && songs.Count >= 30)));
                QqListTitle.Text = currentPlaylistName;
                if (qqSongsFull.Count == 0)
                {
                    QqEmptyHint.Text = Lang.T("歌单为空");
                    QqEmptyHint.Visibility = Visibility.Visible;
                }
            }
            catch (Exception ex)
            {
                SetQqStatus(false, Lang.T("加载歌单歌曲失败：") + ex.Message);
            }
            finally
            {
                qqLoading = false;
            }
            if (reset && qqHasMore && gen == qqListGeneration && qqTab == "playlists" &&
                currentPlaylistId == targetPlaylistId)
                _ = PreloadRemainingQqSongsAsync(gen, "playlists", targetPlaylistId);
        }

        private void QqBackToPlaylists_Click(object sender, RoutedEventArgs e)
        {
            currentPlaylistId = 0;
            QqBackToPlaylists.Visibility = Visibility.Collapsed;
            QqSongScroller.Visibility = Visibility.Collapsed;
            QqPlaylistScroller.Visibility = Visibility.Visible;
            _ = LoadQqPlaylistsAsync();
        }

        private void QqSearchBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
                _ = DoQqSearchAsync(reset: true);
        }

        private async void QqSearchBtn_Click(object sender, RoutedEventArgs e)
        {
            await DoQqSearchAsync(reset: true);
        }

        private async Task DoQqSearchAsync(bool reset)
        {
            var keyword = QqSearchBox.Text.Trim();
            if (string.IsNullOrEmpty(keyword))
                return;
            if (qqLoading)
                return;
            qqLoading = true;
            if (reset) qqListGeneration++;
            var gen = qqListGeneration;
            try
            {
                var page = reset ? 1 : qqPage + 1;
                var data = await qqApi.SearchAsync(keyword, page, 30);
                if (gen != qqListGeneration || qqTab != "search")
                    return;
                var songs = QqApiClient.ParseSongs(data);
                UpdateQqListCount(data);
                if (reset) QqFilterBox.Text = "";
                AppendQqSongsToModel(songs, reset);
                qqPage = page;
                qqHasMore = songs.Count > 0;
                QqListTitle.Text = string.Format(Lang.F("搜索：{0}"), keyword);
                if (qqSongsFull.Count == 0)
                {
                    QqEmptyHint.Text = Lang.T("没有找到相关歌曲");
                    QqEmptyHint.Visibility = Visibility.Visible;
                }
            }
            catch (Exception ex)
            {
                SetQqStatus(false, Lang.T("搜索失败：") + ex.Message);
            }
            finally
            {
                qqLoading = false;
            }
        }


        private void QqSongScroller_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 200)
                _ = LoadQqNextPageAsync();
        }

        /// <summary>
        /// 歌单/收藏内维护完整底层列表：以 qqShownMids 去重追加到 qqSongsFull，
        /// 再按当前过滤关键字与排序重建界面列表，防止分页或过滤互相覆盖丢歌。
        /// </summary>
        private int AppendQqSongsToModel(IEnumerable<QqSongItem> songs, bool reset)
        {
            if (reset)
            {
                qqSongsFull.Clear();
                qqShownMids.Clear();
            }
            var added = 0;
            foreach (var song in songs)
            {
                if (!qqShownMids.Add(song.Mid)) continue;
                qqSongsFull.Add(song);
                added++;
            }
            RebuildVisibleQqSongs();
            return added;
        }

        private void SyncQqSongsFull()
        {
            RebuildVisibleQqSongs();
        }

        private void RebuildVisibleQqSongs()
        {
            var kw = QqFilterBox?.Text.Trim() ?? "";
            IEnumerable<QqSongItem> view = string.IsNullOrEmpty(kw)
                ? qqSongsFull
                : qqSongsFull.Where(s =>
                    s.Title.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                    s.Singer.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                    s.Album.Contains(kw, StringComparison.OrdinalIgnoreCase));
            var list = view.ToList();
            var sortKey = CurrentQqSortKey();
            if (sortKey != "default")
                ApplyQqSort(list, sortKey);
            qqSongs.Clear();
            foreach (var s in list)
                qqSongs.Add(s);
            ApplyFavStateToLists();
        }

        /// <summary>打开歌单/收藏首屏后，后台自动把剩余页补齐进内存，保证列表内搜歌能搜全。</summary>
        private async Task PreloadRemainingQqSongsAsync(int gen, string expectedTab, long expectedPlaylistId)
        {
            try
            {
                for (var step = 0; step < 100; step++)
                {
                    if (gen != qqListGeneration || qqTab != expectedTab) return;
                    if (expectedTab == "playlists" && currentPlaylistId != expectedPlaylistId) return;
                    if (!qqHasMore) return;
                    if (qqLoading)
                    {
                        await Task.Delay(60);
                        continue;
                    }
                    await LoadQqNextPageAsync();
                    await Task.Delay(30);
                }
            }
            catch
            {
                // 后台预加载失败不影响首屏交互和手动滚动翻页
            }
        }

        /// <summary>拉取「我喜欢的音乐」列表，构建收藏 mid 集合并刷新各列表红心。</summary>
        private async Task RefreshFavSetAsync()
        {
            if (!qqApi.IsLoggedIn)
                return;
            try
            {
                var mids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                // QQ 的 CgiGetDiss 对 song_num 有上限，请求 100 也可能只回 30，
                // 必须用 hasmore 判断翻页，否则收藏集合被截断（红心状态错乱、已收藏的歌被判成未收藏）
                for (var page = 1; page <= 200; page++)
                {
                    var data = await qqApi.GetFavSongsAsync(page, 30);
                    var list = QqApiClient.ParseSongs(data);
                    foreach (var s in list)
                        mids.Add(s.Mid);
                    if (list.Count == 0 || !QqApiClient.HasMore(data))
                        break;
                }
                favMidSet.Clear();
                foreach (var m in mids)
                    favMidSet.Add(m);
                await Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(ApplyFavStateToLists));
            }
            catch
            {
                // 收藏状态获取失败不影响使用
            }
        }

        /// <summary>按收藏集合刷新各列表歌曲的红心状态。</summary>
        private void ApplyFavStateToLists()
        {
            foreach (var s in qqSongs) s.IsFav = favMidSet.Contains(s.Mid);
            foreach (var s in qqSingerSongs) s.IsFav = favMidSet.Contains(s.Mid);
            foreach (var s in qqSearchSongs) s.IsFav = favMidSet.Contains(s.Mid);
            foreach (var t in queueTracks) t.IsFav = !string.IsNullOrEmpty(t.QqMid) && favMidSet.Contains(t.QqMid);
        }

        /// <summary>歌曲行红心按钮：收藏 / 取消收藏（我的收藏歌单 dirid=201）。</summary>
        /// <summary>红心按下即 handled：阻止外层行按钮进入按下状态（避免点击收藏却触发行播放）。</summary>
        private void QqSongFav_PreviewDown(object sender, MouseButtonEventArgs e) => e.Handled = true;

        /// <summary>歌曲行红心：收藏 / 取消收藏（我的收藏歌单 dirid=201）。</summary>
        private async void QqSongFav_MouseUp(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (sender is not System.Windows.Shapes.Path p || p.Tag is not QqSongItem song)
                return;
            await ToggleFavAsync(song);
        }

        private async Task ToggleFavAsync(QqSongItem song)
        {
            if (song.Id <= 0)
            {
                SetStatus(Lang.T("该歌曲缺少 ID，无法收藏"));
                LogQqDebug("收藏失败: 歌曲缺少 ID " + song.Mid);
                return;
            }
            // 以服务端收藏集合为准：本地列表里同一首歌可能有多份拷贝（队列/收藏/搜索结果），
            // 只看 song.IsFav 会拿到过期状态，表现就是「取消收藏反而又收藏了一次」
            var target = !string.IsNullOrEmpty(song.Mid) ? !favMidSet.Contains(song.Mid) : !song.IsFav;
            try
            {
                if (target)
                    await qqApi.AddFavSongAsync(song.Id, song.SongType);
                else
                    await qqApi.RemoveFavSongAsync(song.Id, song.SongType);
                  song.IsFav = target;
                  if (target) favMidSet.Add(song.Mid); else favMidSet.Remove(song.Mid);
                  ApplyFavStateToLists();
                  SetStatus(target ? $"已收藏：{song.Title}" : $"已取消收藏：{song.Title}");
                  LogQqDebug(string.Format(Lang.F("收藏操作: {0} id={1} type={2} -> {3}"), song.Title, song.Id, song.SongType, target));
              }
              catch (Exception ex)
              {
                  SetStatus(Lang.T("收藏操作失败：") + ex.Message);
                  LogQqDebug("收藏操作失败: " + ex);
              }
          }

        /// <summary>播放队列红心：按队列项收藏 / 取消收藏。</summary>
        private async Task ToggleQueueFavAsync(QueueTrack track)
        {
            var song = track.QqSong;
            if (song == null)
                song = qqSongs.FirstOrDefault(s => s.Mid == track.QqMid)
                    ?? qqSearchSongs.FirstOrDefault(s => s.Mid == track.QqMid)
                    ?? qqSingerSongs.FirstOrDefault(s => s.Mid == track.QqMid);
            if (song != null && song.Id > 0)
            {
                await ToggleFavAsync(song);
                return;
            }
            if (string.IsNullOrEmpty(track.QqMid))
                return;
            // 恢复的队列项可能缺少歌曲 ID，先从详情接口解析
            var songId = song?.Id > 0 ? song.Id : await qqApi.ResolveSongIdAsync(track.QqMid);
            if (songId <= 0)
            {
                SetStatus(Lang.T("该歌曲缺少 ID，无法收藏"));
                LogQqDebug("收藏失败: 歌曲缺少 ID " + track.QqMid);
                return;
            }
            var target = !track.IsFav;
            try
            {
                if (target)
                    await qqApi.AddFavSongAsync(songId, 0);
                else
                    await qqApi.RemoveFavSongAsync(songId, 0);
                track.IsFav = target;
                if (target) favMidSet.Add(track.QqMid); else favMidSet.Remove(track.QqMid);
                ApplyFavStateToLists();
                SetStatus(target ? $"已收藏：{track.Title}" : $"已取消收藏：{track.Title}");
                LogQqDebug(string.Format(Lang.F("收藏操作(队列): {0} id={1} -> {2}"), track.Title, songId, target));
            }
            catch (Exception ex)
            {
                SetStatus(Lang.T("收藏操作失败：") + ex.Message);
                LogQqDebug("收藏操作失败: " + ex);
            }
        }

        /// <summary>
        /// 远控红心：按 mid 收藏/取消收藏。手机端可能显示电脑端当前未持有的列表项，
        /// 本地列表找不到时按 mid 解析歌曲 ID 而不是静默丢弃，否则手机点红心会「没反应」。
        /// </summary>
        private async Task ToggleFavByMidAsync(string mid)
        {
            if (string.IsNullOrEmpty(mid))
                return;
            var song = qqSongs.FirstOrDefault(s => s.Mid == mid)
                ?? qqSearchSongs.FirstOrDefault(s => s.Mid == mid)
                ?? qqSingerSongs.FirstOrDefault(s => s.Mid == mid);
            if (song != null)
            {
                await ToggleFavAsync(song);
                return;
            }
            var track = queueTracks.FirstOrDefault(t => t.QqMid == mid);
            if (track != null)
            {
                await ToggleQueueFavAsync(track);
                return;
            }
            var songId = await qqApi.ResolveSongIdAsync(mid);
            if (songId <= 0)
            {
                SetStatus(Lang.T("该歌曲缺少 ID，无法收藏"));
                LogQqDebug("收藏失败: 歌曲缺少 ID " + mid);
                return;
            }
            var target = !favMidSet.Contains(mid);
            try
            {
                if (target)
                    await qqApi.AddFavSongAsync(songId, 0);
                else
                    await qqApi.RemoveFavSongAsync(songId, 0);
                if (target) favMidSet.Add(mid); else favMidSet.Remove(mid);
                ApplyFavStateToLists();
                SetStatus(target ? $"已收藏：{mid}" : $"已取消收藏：{mid}");
                LogQqDebug(string.Format(Lang.F("收藏操作(远控): {0} id={1} -> {2}"), mid, songId, target));
            }
            catch (Exception ex)
            {
                SetStatus(Lang.T("收藏操作失败：") + ex.Message);
                LogQqDebug("收藏操作失败: " + ex);
            }
        }

        /// <summary>拉取「收藏的专辑」列表，构建收藏专辑 mid 集合。</summary>
        private async Task RefreshFavAlbumsSetAsync()
        {
            if (!qqApi.IsLoggedIn)
                return;
            try
            {
                var mids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var collected = 0;
                for (var page = 1; page <= 8; page++)
                {
                    var data = await qqApi.GetFavAlbumsAsync(page, 50);
                    var list = QqApiClient.ParseAlbums(data);
                    foreach (var a in list)
                        mids.Add(a.AlbumMid);
                    collected += list.Count;
                    var total = GetQqTotal(data);
                    if (total > 0 && collected >= total)
                        break;
                    if (list.Count == 0)
                        break;
                }
                favAlbumMidSet.Clear();
                foreach (var m in mids)
                    favAlbumMidSet.Add(m);
                await Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(ApplyFavStateToAlbums));
            }
            catch
            {
                // 专辑收藏状态获取失败不影响使用
            }
        }

        /// <summary>按收藏专辑集合刷新各列表专辑的红心状态。</summary>
        private void ApplyFavStateToAlbums()
        {
            foreach (var a in qqAlbums) a.IsFav = favAlbumMidSet.Contains(a.AlbumMid);
            foreach (var a in qqSearchAlbums) a.IsFav = favAlbumMidSet.Contains(a.AlbumMid);
            foreach (var a in qqSingerAlbums) a.IsFav = favAlbumMidSet.Contains(a.AlbumMid);
        }

        /// <summary>专辑行红心：收藏 / 取消收藏（收藏的专辑）。</summary>
        private async Task ToggleFavAlbumAsync(QqAlbumInfo album)
        {
            if (album.AlbumId <= 0)
            {
                SetStatus(Lang.T("该专辑缺少 ID，无法收藏"));
                LogQqDebug("收藏专辑失败: 缺少专辑 ID " + album.AlbumMid);
                return;
            }
            var target = !album.IsFav;
            try
            {
                if (target)
                    await qqApi.AddFavAlbumAsync(album.AlbumId);
                else
                    await qqApi.RemoveFavAlbumAsync(album.AlbumId);
                album.IsFav = target;
                if (target) favAlbumMidSet.Add(album.AlbumMid); else favAlbumMidSet.Remove(album.AlbumMid);
                ApplyFavStateToAlbums();
                SetStatus(target ? $"已收藏专辑：{album.Name}" : $"已取消收藏专辑：{album.Name}");
                LogQqDebug(string.Format(Lang.F("收藏专辑操作: {0} id={1} -> {2}"), album.Name, album.AlbumId, target));
            }
            catch (Exception ex)
            {
                SetStatus(Lang.T("收藏专辑操作失败：") + ex.Message);
                LogQqDebug("收藏专辑操作失败: " + ex);
            }
        }

        private void QqAlbumFav_PreviewDown(object sender, MouseButtonEventArgs e) => e.Handled = true;

        private async void QqAlbumFav_MouseUp(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (sender is not System.Windows.Shapes.Path p || p.Tag is not QqAlbumInfo album)
                return;
            await ToggleFavAlbumAsync(album);
        }

        private void QueueFav_PreviewDown(object sender, MouseButtonEventArgs e) => e.Handled = true;

        private async void QueueFav_MouseUp(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (sender is not System.Windows.Shapes.Path p || p.Tag is not QueueTrack track)
                return;
            await ToggleQueueFavAsync(track);
        }

        private void ApplyQqFilter()
        {
            if (QqFilterBox == null) return;
            RebuildVisibleQqSongs();
        }

        private void QqFilter_Changed(object sender, TextChangedEventArgs e)
        {
            if (!loaded) return;
            RebuildVisibleQqSongs();
        }

        // ---------------- 在线搜索（单曲/专辑/歌手） ----------------

        private List<QqSongItem> qqSingerSongsFull = new();
        private List<QqAlbumInfo> qqSingerAlbumsFull = new();

        private void QqOnlineSearch_Click(object sender, RoutedEventArgs e)
        {
            QqSingerView.Visibility = Visibility.Collapsed;
            QqSearchOverlay.Visibility = Visibility.Visible;
            QqOnlineSearchBox.Focus();
        }

        private void QqSearchClose_Click(object sender, RoutedEventArgs e)
        {
            QqSearchOverlay.Visibility = Visibility.Collapsed;
        }

        private void QqOnlineSearchBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
                _ = DoQqOnlineSearchAsync();
        }

        private async void QqOnlineSearchGo_Click(object sender, RoutedEventArgs e)
        {
            await DoQqOnlineSearchAsync();
        }

        private async Task DoQqOnlineSearchAsync()
        {
            var keyword = QqOnlineSearchBox.Text.Trim();
            if (string.IsNullOrEmpty(keyword) || qqSearchLoading)
                return;
            qqSearchLoading = true;
            try
            {
                var data = await qqApi.SearchAsync(keyword, 1, 30);
                qqSearchSongs.Clear();
                foreach (var s in QqApiClient.ParseSongs(data)) qqSearchSongs.Add(s);
                qqSearchAlbums.Clear();
                foreach (var a in QqApiClient.ParseAlbums(data)) qqSearchAlbums.Add(a);
                qqSearchSingers.Clear();
                foreach (var sg in QqApiClient.ParseSingers(data)) qqSearchSingers.Add(sg);
                ShowQqSearchTab(currentSearchTab);
                ApplyFavStateToLists();
                ApplyFavStateToAlbums();
                SetQqStatus(true, string.Format(Lang.F("搜索「{0}」完成"), keyword));
            }
            catch (Exception ex)
            {
                SetQqStatus(false, Lang.T("在线搜索失败：") + ex.Message);
            }
            finally
            {
                qqSearchLoading = false;
            }
        }

        private void QqSearchTab_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string tag)
                ShowQqSearchTab(tag);
        }

        private void ShowQqSearchTab(string tab)
        {
            currentSearchTab = tab;
            QqSearchSongList.Visibility = tab == "song" ? Visibility.Visible : Visibility.Collapsed;
            QqSearchAlbumList.Visibility = tab == "album" ? Visibility.Visible : Visibility.Collapsed;
            QqSearchSingerList.Visibility = tab == "singer" ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void QqSearchSong_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is QqSongItem song)
            {
                // 播放后保留搜索页，由用户自行关闭；整个搜索单曲列表入队
                await PlayQqSongWithPlaylistAsync(song, qqSearchSongs.ToList());
            }
        }

        private async void QqSearchAlbum_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is QqAlbumInfo album)
            {
                qqBackTarget = "search";
                await OpenAlbumAsync(album);
            }
        }

        private async void QqSearchSinger_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is QqSingerInfo singer)
                await OpenSingerAsync(singer);
        }

        // ---------------- 歌手页 ----------------

        private async Task OpenSingerAsync(QqSingerInfo singer)
        {
            qqBackTarget = "search";
            currentSingerMid = singer.SingerMid;
            currentSingerName = singer.Name;
            QqSearchOverlay.Visibility = Visibility.Collapsed;
            QqSingerView.Visibility = Visibility.Visible;
            QqHomeScroller.Visibility = Visibility.Collapsed;
            QqPlaylistScroller.Visibility = Visibility.Collapsed;
            QqAlbumScroller.Visibility = Visibility.Collapsed;
            QqSongScroller.Visibility = Visibility.Collapsed;
            QqSingerAvatar.Source = null;
            QqSingerName.Text = singer.Name;
            QqSingerDescText.Text = "";
            QqSingerFilterBox.Text = "";
            currentSingerTab = "songs";
            _ = LoadSingerInfoAsync();
            await LoadSingerSongsAsync(reset: true);
        }

        private void QqSingerBack_Click(object sender, RoutedEventArgs e)
        {
            QqSingerView.Visibility = Visibility.Collapsed;
            QqSearchOverlay.Visibility = Visibility.Visible;
        }

        private async Task LoadSingerInfoAsync()
        {
            try
            {
                var info = await qqApi.GetSingerInfoAsync(currentSingerMid);
                var desc = await qqApi.GetSingerDescAsync(currentSingerMid);
                var name = TryGetString(info, "name") ?? currentSingerName;
                var d = TryGetString(desc, "desc") ?? TryGetString(desc, "description") ?? "";
                if (string.IsNullOrEmpty(d))
                    d = TryGetString(info, "desc") ?? "";
                // 歌手介绍在 desc 的 singer_list[0].ex_info.desc；头像在 info 的 base_info.avatar
                if (string.IsNullOrEmpty(d) &&
                    desc.TryGetProperty("singer_list", out var sl) && sl.ValueKind == JsonValueKind.Array &&
                    sl.GetArrayLength() > 0)
                {
                    var s0 = sl[0];
                    if (s0.TryGetProperty("ex_info", out var ex) &&
                        ex.TryGetProperty("desc", out var dv) && dv.ValueKind == JsonValueKind.String)
                        d = dv.GetString() ?? "";
                }
                string avatar = "";
                if (info.TryGetProperty("base_info", out var bi) &&
                    bi.TryGetProperty("avatar", out var av) && av.ValueKind == JsonValueKind.String)
                    avatar = av.GetString() ?? "";
                if (avatar.StartsWith("//", StringComparison.Ordinal))
                    avatar = "https:" + avatar;
                Dispatcher.Invoke(() =>
                {
                    QqSingerName.Text = name;
                    QqSingerDescText.Text = d;
                    if (!string.IsNullOrEmpty(avatar))
                        QqSingerAvatar.Source = new System.Windows.Media.Imaging.BitmapImage(new Uri(avatar));
                });
            }
            catch
            {
                // 信息/介绍拿不到不影响浏览
            }
        }

        private async void QqSingerTab_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not string tag)
                return;
            currentSingerTab = tag;
            QqSingerFilterBox.Text = "";
            QqSingerSongList.Visibility = tag == "songs" ? Visibility.Visible : Visibility.Collapsed;
            QqSingerAlbumList.Visibility = tag == "albums" ? Visibility.Visible : Visibility.Collapsed;
            if (tag == "songs" && qqSingerSongs.Count == 0)
                await LoadSingerSongsAsync(reset: true);
            else if (tag == "albums" && qqSingerAlbums.Count == 0)
                await LoadSingerAlbumsAsync(reset: true);
        }

        private async Task LoadSingerSongsAsync(bool reset)
        {
            if (qqSingerLoading) return;
            if (!reset && !qqSingerHasMore) return;
            qqSingerLoading = true;
            try
            {
                var page = reset ? 1 : qqSingerPage + 1;
                var data = await qqApi.GetSingerSongsAsync(currentSingerMid, page, 30);
                var songs = QqApiClient.ParseSongs(data);
                if (reset)
                {
                    qqSingerSongsFull.Clear();
                    qqSingerShownMids.Clear();
                }
                var added = 0;
                foreach (var s in songs)
                {
                    if (qqSingerShownMids.Add(s.Mid))
                    {
                        qqSingerSongsFull.Add(s);
                        added++;
                    }
                }
                qqSingerPage = page;
                var total = GetQqTotal(data);
                qqSingerHasMore = songs.Count > 0 && (total > 0 ? qqSingerShownMids.Count < total : added > 0);
                ApplySingerFilter();
                ApplyFavStateToLists();
            }
            catch (Exception ex)
            {
                SetQqStatus(false, Lang.T("加载歌手歌曲失败：") + ex.Message);
            }
            finally
            {
                qqSingerLoading = false;
            }
        }

        private async Task LoadSingerAlbumsAsync(bool reset)
        {
            if (qqSingerLoading) return;
            qqSingerLoading = true;
            try
            {
                // 歌手专辑数量有限（一般几十张），全量拉取后统一排序：
                // 正经发行专辑（非 Live）优先，同组内按发行时间从新到旧。
                if (reset)
                {
                    qqSingerAlbumPage = 1;
                    qqSingerAlbumsAllLoaded = false;
                }
                var albums = new List<QqAlbumInfo>();
                for (var p = qqSingerAlbumPage; !qqSingerAlbumsAllLoaded; p++)
                {
                    var data = await qqApi.GetSingerAlbumsAsync(currentSingerMid, p, 30);
                    var batch = QqApiClient.ParseAlbums(data);
                    if (batch.Count == 0)
                    {
                        qqSingerAlbumsAllLoaded = true;
                        break;
                    }
                    albums.AddRange(batch);
                    qqSingerAlbumPage = p;
                    var total = GetQqTotal(data);
                    if (total > 0 && albums.Count >= total)
                    {
                        qqSingerAlbumsAllLoaded = true;
                        break;
                    }
                }
                albums.Sort(CompareAlbumsByDate);
                if (reset)
                    qqSingerAlbums.Clear();
                foreach (var a in albums) qqSingerAlbums.Add(a);
                qqSingerAlbumsFull = qqSingerAlbums.ToList();
                ApplyFavStateToAlbums();
                ApplySingerFilter();
            }
            catch (Exception ex)
            {
                SetQqStatus(false, Lang.T("加载歌手专辑失败：") + ex.Message);
            }
            finally
            {
                qqSingerLoading = false;
            }
        }

        /// <summary>歌手页列表滚到底时加载下一页（歌曲/专辑分别翻页）。</summary>
        private void QqSingerScroller_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 120)
            {
                if (currentSingerTab == "songs")
                    _ = LoadSingerSongsAsync(reset: false);
                else
                    _ = LoadSingerAlbumsAsync(reset: false);
            }
        }

        private void QqSingerFilter_Changed(object sender, TextChangedEventArgs e)
        {
            if (!loaded) return;
            ApplySingerFilter();
        }

        private void ApplySingerFilter()
        {
            var kw = QqSingerFilterBox.Text.Trim();
            if (currentSingerTab == "songs")
            {
                qqSingerSongs.Clear();
                foreach (var s in qqSingerSongsFull)
                {
                    if (string.IsNullOrEmpty(kw) ||
                        s.Title.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                        s.Singer.Contains(kw, StringComparison.OrdinalIgnoreCase))
                        qqSingerSongs.Add(s);
                }
            }
            else
            {
                qqSingerAlbums.Clear();
                foreach (var a in qqSingerAlbumsFull)
                {
                    if (string.IsNullOrEmpty(kw) ||
                        a.Name.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                        a.Singer.Contains(kw, StringComparison.OrdinalIgnoreCase))
                        qqSingerAlbums.Add(a);
                }
            }
        }

        private async void QqSingerSong_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is QqSongItem song)
            {
                // 播放当前页面歌曲时把整个歌手歌曲列表加入播放队列（缓冲列表，不全量重建）
                await PlayQqSongWithPlaylistAsync(song, qqSingerSongs.ToList());
            }
        }

        private async void QqSingerAlbum_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is QqAlbumInfo album)
            {
                qqBackTarget = "singer";
                await OpenAlbumAsync(album);
            }
        }

        // ---------------- 专辑 ----------------

        private async void QqAlbum_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is QqAlbumInfo album)
            {
                qqBackTarget = "favalbums";
                await OpenAlbumAsync(album);
            }
        }

        private async Task OpenAlbumAsync(QqAlbumInfo album)
        {
            qqListGeneration++;
            currentAlbumMid = album.AlbumMid;
            currentPlaylistName = album.Name;
            qqTab = "album";
            QqSearchOverlay.Visibility = Visibility.Collapsed;
            QqSingerView.Visibility = Visibility.Collapsed;
            QqHomeScroller.Visibility = Visibility.Collapsed;
            QqPlaylistScroller.Visibility = Visibility.Collapsed;
            QqAlbumScroller.Visibility = Visibility.Collapsed;
            QqSongScroller.Visibility = Visibility.Visible;
            QqBackToPlaylists.Visibility = Visibility.Collapsed;
            QqHomeBtn.Visibility = Visibility.Visible;
            QqEmptyHint.Visibility = Visibility.Collapsed;
            await LoadQqAlbumSongsAsync(reset: true);
            UpdateRandomPlayVisibility();
        }

        /// <summary>按专辑官方碟号与音轨号（index_cd, index_album）稳定升序排列；缺序号时保持原顺序。</summary>
        private static void SortAlbumSongs(List<QqSongItem> list)
        {
            if (list.Count <= 1 || !list.Any(s => s.IndexAlbum > 0 || s.IndexCd > 0))
                return;
            var ordered = list
                .OrderBy(s => s.IndexCd > 0 ? s.IndexCd : 0)
                .ThenBy(s => s.IndexAlbum > 0 ? s.IndexAlbum : int.MaxValue)
                .ToList();
            list.Clear();
            list.AddRange(ordered);
        }

        private async Task LoadQqAlbumSongsAsync(bool reset)
        {
            try
            {
                // GetAlbumSongList 接口按热度/非固定顺序返回：拉取全部曲目后按 (index_cd, index_album) 排成专辑正序
                var all = new List<QqSongItem>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (var p = 1; p <= 50; p++)
                {
                    var data = await qqApi.GetAlbumSongsAsync(currentAlbumMid, p, 100);
                    var batch = QqApiClient.ParseSongs(data);
                    if (batch.Count == 0)
                        break;
                    var added = 0;
                    foreach (var s in batch)
                    {
                        if (seen.Add(s.Mid))
                        {
                            all.Add(s);
                            added++;
                        }
                    }
                    var total = GetQqTotal(data);
                    if (total > 0 && all.Count >= total)
                        break;
                    if (batch.Count < 100 || added == 0)
                        break;
                }
                SortAlbumSongs(all);
                QqFilterBox.Text = "";
                AppendQqSongsToModel(all, reset: true);
                qqPage = 1;
                qqHasMore = false;
                QqListTitle.Text = currentPlaylistName;
                QqListCountText.Text = string.Format(Lang.F("{0} 首"), qqSongsFull.Count);
                if (qqSongsFull.Count == 0)
                {
                    QqEmptyHint.Text = Lang.T("专辑为空");
                    QqEmptyHint.Visibility = Visibility.Visible;
                }
            }
            catch (Exception ex)
            {
                SetQqStatus(false, Lang.T("加载专辑失败：") + ex.Message);
            }
        }

        private async Task LoadQqFavAlbumsAsync()
        {
            try
            {
                var parsed = new List<QqAlbumInfo>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (var page = 1; page <= 20; page++)
                {
                    var data = await qqApi.GetFavAlbumsAsync(page, 50);
                    if (page == 1)
                    {
                        LogQqDebug("收藏专辑返回: " + data.ToString().Length + " 字符, 前 600: " +
                                   data.ToString().Substring(0, Math.Min(600, data.ToString().Length)));
                    }
                    var batch = QqApiClient.ParseAlbums(data);
                    if (batch.Count == 0) break;
                    var added = 0;
                    foreach (var a in batch)
                    {
                        if (seen.Add(a.AlbumMid))
                        {
                            parsed.Add(a);
                            added++;
                        }
                    }
                    var total = GetQqTotal(data);
                    if (total > 0 && parsed.Count >= total) break;
                    if (added == 0 || !QqApiClient.HasMore(data) && batch.Count < 50 && total <= 0) break;
                }
                qqAlbums.Clear();
                LogQqDebug("收藏专辑解析: " + parsed.Count + " 张; 首张 Singer=[" +
                           (parsed.Count > 0 ? parsed[0].Singer : "空") + "] 日期=[" +
                           (parsed.Count > 0 ? parsed[0].Date : "空") + "]");
                // 收藏专辑直接沿用 QQ 音乐自己的顺序（接口返回顺序 = 客户端「收藏时间倒序」），
                // 不再按发行日期重排：用户要的是和 QQ 音乐客户端里看到的一致
                if (parsed.Count > 0)
                    LogQqDebug(string.Format("收藏专辑顺序(QQ 原始顺序): {0} → {1}",
                        parsed[0].Name, parsed[parsed.Count - 1].Name));
                foreach (var a in parsed)
                    qqAlbums.Add(a);
                ApplyFavStateToAlbums();
                QqListCountText.Text = string.Format(Lang.F("{0} 张专辑"), qqAlbums.Count);
            }
            catch (Exception ex)
            {
                LogQqDebug("加载收藏专辑失败: " + ex.Message);
                SetQqStatus(false, Lang.T("加载收藏专辑失败：") + ex.Message);
            }
        }

        /// <summary>专辑排序：正经发行专辑优先，其次按发行日期从新到旧，日期缺失的排在最后。</summary>
        private static int CompareAlbumsByDate(QqAlbumInfo x, QqAlbumInfo y)
        {
            if (x.IsLive != y.IsLive) return x.IsLive ? 1 : -1;
            var dx = NormalizeAlbumDate(x.Date);
            var dy = NormalizeAlbumDate(y.Date);
            if (dx != dy) return dy.CompareTo(dx);
            return string.Compare(x.Name, y.Name, StringComparison.CurrentCultureIgnoreCase);
        }

        /// <summary>把 QQ 音乐的多种发行日期写法（2024-09-20 / 2024年 / 202409）归一成 yyyyMMdd。</summary>
        private static int NormalizeAlbumDate(string? date)
        {
            if (string.IsNullOrWhiteSpace(date)) return 0;
            var digits = new string(date.Where(char.IsDigit).ToArray());
            if (digits.Length >= 8 && int.TryParse(digits.Substring(0, 8), out var full)) return full;
            if (digits.Length == 6 && int.TryParse(digits + "01", out var ym)) return ym;
            if (digits.Length == 4 && int.TryParse(digits + "0101", out var y)) return y;
            return 0;
        }

        private static string? TryGetString(JsonElement el, string name) =>
            el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
                ? v.GetString()
                : null;

        private Task LoadQqNextPageAsync() => qqTab switch
        {
            "fav" => LoadQqFavAsync(reset: false),
            "playlists" when currentPlaylistId > 0 => LoadQqPlaylistSongsAsync(reset: false),
            "album" when currentAlbumMid.Length > 0 => Task.CompletedTask, // 专辑曲目已全量加载
            "search" => DoQqSearchAsync(reset: false),
            "radar" => LoadMoreRadarAsync(),
            _ => Task.CompletedTask
        };



        private int currentQueueIndex = -1;
        private int playGeneration;   // 播放会话代际号：切歌后使旧的下载/播放回调失效
        private int queueAdvanceGate; // 同一时刻只允许一个切歌流程修改索引
        private DateTime lastQueueAdvanceTime = DateTime.MinValue; // 防止多个触发源在几百毫秒内连跳
        private int consecutiveSkipCount;              // 连续因文件/播放失败跳过的次数
        private DateTime skipStreakStart = DateTime.MinValue;
        private bool cacheBusy;
        private DateTime lastPlayStart = DateTime.MinValue;
        // QQ 播放上报：按真实播放墙钟计时，暂停/拖动不累计
        private readonly Stopwatch playSessionClock = new();
        private QueueTrack? playSessionTrack;
        private bool playSessionActive;
        private bool playlistAutoExtend;
        private int qqListTotal;
        private readonly Random shuffleRng = new();
        private bool queueSelectMode;
        private DateTime lastQueueSave = DateTime.MinValue;

        /// <summary>QQ 来源前缀（中英共用「QQ音乐」这个 key，避免再维护带空格的变体）。</summary>
        private static string QqSourcePrefix => Lang.T("QQ音乐") + " · ";

        private string CacheDir => settings.ResolvedCachePath;

        private async void QqSong_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is QqSongItem song)
                await PlayQqSongWithPlaylistAsync(song);
        }

        /// <summary>流媒体列表右键：只把这一首插到当前播放项后面，不重建整个队列。</summary>
        private void QqSongInsertToQueue_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not MenuItem mi || mi.Tag is not QqSongItem song)
                return;
            var track = MakeQqTrack(song);
            var insertAt = currentQueueIndex >= 0 && currentQueueIndex < queueTracks.Count
                ? currentQueueIndex + 1
                : queueTracks.Count;
            queueTracks.Insert(insertAt, track);
            if (currentQueueIndex < 0) currentQueueIndex = 0;
            ApplyFavStateToLists();
            SetStatus(string.Format(Lang.F("已插入到播放队列：{0}"), song.Title));
            LogQqDebug(string.Format(Lang.F("插入播放队列: {0} @{1}"), song.Title, insertAt));
        }

        /// <summary>列表封面加载失败（无专辑图/404）时隐藏图片，露出占位音符图标。</summary>
        private void QqCover_ImageFailed(object sender, ExceptionRoutedEventArgs e)
        {
            if (sender is Image img) img.Visibility = Visibility.Collapsed;
        }

        /// <summary>歌手头像加载失败时隐藏，露出占位头像图标。</summary>
        private void QqAvatar_ImageFailed(object sender, ExceptionRoutedEventArgs e)
        {
            if (sender is Image img) img.Visibility = Visibility.Collapsed;
        }

        /// <summary>单击播放：以点击的歌为首入队已加载列表（动态/每日列表即全量），随后播放并预缓存下一首。</summary>
        /// <summary>
        /// 单击播放。pageList 非空时（歌手页/搜索弹窗）以点击歌为首、把整个页面列表入队
        /// （列表缓冲：只入队当前已加载的页面歌曲，不做全量重建）。
        /// </summary>
        private async Task PlayQqSongWithPlaylistAsync(QqSongItem song, IReadOnlyList<QqSongItem>? pageList = null)
        {
            lastPlayStart = DateTime.UtcNow;
            StopOutput();

            // 三种来源统一成同一条规则：队列就是这份列表本身的顺序，播放位置定位到点击的那首歌。
            // 不能把点击的歌挪到队首，否则「下一首」会变成列表里的第一首，和用户看到的顺序对不上。
            List<QqSongItem> source;
            var needSort = false;
            if (pageList != null)
            {
                // 歌手页/搜索页：页面列表即队列（本身就是显示顺序）
                source = new List<QqSongItem>(pageList);
            }
            else if (qqTab == "radar" || qqTab == "daily30")
            {
                // 动态/每日列表使用完整未过滤列表，避免开着搜索过滤点歌时队列只剩筛选结果
                source = qqSongsFull.Count > 0 ? new List<QqSongItem>(qqSongsFull) : new List<QqSongItem>(qqSongs);
            }
            else
            {
                SetStatus(Lang.T("正在加载整个歌单…"));
                source = await LoadEntireQqListAsync();
                if (source.Count == 0)
                {
                    SetStatus(Lang.T("歌单为空"));
                    return;
                }
                // 全量列表是重新分页拉来的接口顺序，必须套用和显示列表一样的排序，
                // 否则用户按歌名/时长排过序后，队列顺序和屏幕上看到的完全不是一回事
                needSort = true;
            }
            if (source.All(s => s.Mid != song.Mid)) source.Insert(0, song);
            if (needSort) ApplyQqSort(source, CurrentQqSortKey());

            queueTracks.Clear();
            foreach (var s in source) queueTracks.Add(MakeQqTrack(s));
            currentQueueIndex = 0;
            for (var i = 0; i < queueTracks.Count; i++)
            {
                if (queueTracks[i].QqMid != song.Mid) continue;
                currentQueueIndex = i;
                break;
            }
            ApplyFavStateToLists();
            UpdateQueueEmptyHint();
            await PlayCurrentQueueAsync();

        }

        /// <summary>后台拉取整个歌单，按顺序/随机重建播放队列，当前播放的歌（按 Mid）保持队首。</summary>

        private static QueueTrack MakeQqTrack(QqSongItem s) => new()
        {
            Title = s.Title,
            Singer = s.Singer,
            Source = "QQ音乐",
            QqMid = s.Mid,
            AlbumMid = s.AlbumMid,
            QqSong = s
        };

        /// <summary>播放队列当前项；QQ 项未下载时先下载到缓存目录。</summary>
        private async Task PlayCurrentQueueAsync()
        {
            var gen = ++playGeneration; // 本代播放目标；后续切歌会递增，使本代过期的下载/播放回调失效
            // 新目标一旦确定就清掉上一首的「已播完」状态：下一首可能还要下载几十秒，
            // 这期间轮询仍会读到 HQPlayer 的停止态，不能让它反复触发自动切歌。
            ResetHqTrackProgress();
            if (currentQueueIndex < 0 || currentQueueIndex >= queueTracks.Count)
            {
                SetPlaying(false);
                return;
            }
            var track = queueTracks[currentQueueIndex];
            foreach (var t in queueTracks) t.IsCurrent = false;
            track.IsCurrent = true;
            UpdateQueueEmptyHint();
            QueueList.ScrollIntoView(track);

            // 缓存文件已被清理时重新下载
            if (!string.IsNullOrEmpty(track.Path) && !File.Exists(track.Path))
                track.Path = "";

            // 每次起播都按 mid 重新挑一次缓存里最好的文件：
            // 恢复的队列会带着上次记录的路径，而同一首歌后来可能又下载了更高音质的版本，
            // 只认旧 Path 会一直播（并显示）那份旧的 mp3
            if (!string.IsNullOrEmpty(track.QqMid))
            {
                var bestCached = FindCachedFile(track.QqMid);
                if (bestCached != null &&
                    !string.Equals(bestCached, track.Path, StringComparison.OrdinalIgnoreCase))
                {
                    track.Path = bestCached;
                }
                if (bestCached != null) ApplyCachedInfo(track, bestCached);
            }

            if (string.IsNullOrEmpty(track.Path) && !string.IsNullOrEmpty(track.QqMid))
            {
                // 切歌/起播时若无本地文件：暂停播放态并提示加载中，下载完成后再播放
                isPlaying = false;
                SyncPlayIcon();
                UpdateNowPlayingInfo(track.Title, track.Singer, track.Source);
                SetStatus(string.Format(Lang.F("正在加载：{0}…"), track.Title));
                var result = await DownloadQqSongAsync(track.QqSong!, track);
                if (gen != playGeneration) return; // 用户已切到其它曲目，丢弃本次下载结果
                if (result == null)
                {
                    SetStatus(string.Format(Lang.F("下载失败，跳过：{0}"), track.Title));
                    await SkipBrokenTrackAsync("下载失败: " + track.Title);
                    return;
                }
                // 下载期间队列可能被后台全量重建，用 Mid 定位当前项
                if (gen != playGeneration) return;
                var target = queueTracks.FirstOrDefault(t => !string.IsNullOrEmpty(t.QqMid) && t.QqMid == track.QqMid) ?? track;
                track = target;
                track.Path = result.Value.File;
                track.QualityName = result.Value.QualityName;
                track.Source = QqSourcePrefix + track.QualityName;
                track.CacheState = "";
                EnforceCacheLimit();
            }

            if (string.IsNullOrEmpty(track.Path))
            {
                await SkipBrokenTrackAsync("文件路径为空: " + track.Title);
                return;
            }

            track.DownloadProgress = 0;
            // 播放前同步给相邻已缓存项打标（不依赖下载锁，保证上一首/下一首立即显示已缓存）
            MarkCachedIfReady(currentQueueIndex + 1);
            MarkCachedIfReady(currentQueueIndex - 1);
            await PlayQueueTrackAsync(track);
            UpdateJumpButtons();
            _ = CacheAdjacentTracksAsync();

            // 无限推荐：播放接近队列末尾时提前拉取下一页，播完即可无缝续播
            if (qqTab == "radar" && radarHasMore && !radarLoading
                && currentQueueIndex >= queueTracks.Count - 3)
            {
                _ = LoadMoreRadarAsync();
            }
        }

        /// <summary>播放结束自动切下一首，并删除上一首缓存文件。</summary>
        private async Task PlayNextQueueAsync(bool completed = false, bool automatic = false,
            bool force = false)
        {
            // 播放器轮询、系统播放事件、遥控和用户按键都可能在同一瞬间请求切歌。
            // 没有这道闸时每个来源都会给索引 +1，队列就会一路抢跑。
            if (Interlocked.CompareExchange(ref queueAdvanceGate, 1, 0) != 0) return;
            try
            {
                var now = DateTime.UtcNow;
                if (automatic && !force &&
                    (now - lastQueueAdvanceTime).TotalMilliseconds < 1200)
                {
                    LogQqDebug("切歌触发过于频繁，已合并");
                    return;
                }
                lastQueueAdvanceTime = now;
                if (completed) EndPlaySession(true);
                if (currentQueueIndex >= 0 && currentQueueIndex < queueTracks.Count)
                    // 切走后不再标记为待播放，缓存文件保留在缓冲区内由 EnforceCacheLimit 按上限清理
                    queueTracks[currentQueueIndex].CacheState = "";
                currentQueueIndex++;
                if (currentQueueIndex >= queueTracks.Count)
                {
                    // 队列播完：顺序模式下若列表还有下一页则续载后继续
                    if (playlistAutoExtend || qqTab == "radar")
                    {
                        await ExtendQueueAsync();
                        if (currentQueueIndex < queueTracks.Count)
                        {
                            // 续载成功，交给闸门外的统一起播流程
                        }
                        else
                        {
                            SetPlaying(false);
                            SetStatus(Lang.T("队列播放完毕"));
                            return;
                        }
                    }
                    else
                    {
                        SetPlaying(false);
                        SetStatus(Lang.T("队列播放完毕"));
                        return;
                    }
                }
            }
            finally
            {
                Interlocked.Exchange(ref queueAdvanceGate, 0);
            }
            await PlayCurrentQueueAsync();
        }

        /// <summary>队列播到末尾时，加载当前 QQ 列表下一页并追加到队列（顺序模式续载）。</summary>
        private async Task ExtendQueueAsync()
        {
            try
            {
                // 追加起点用队列长度而非列表长度：无限推荐的预载只填了列表没进队列，
                // 用列表长度做起点会跳过预载的歌曲
                var oldCount = queueTracks.Count;
                if (qqTab == "radar")
                {
                    // 无限推荐：等当前在途请求完成（已预载的歌曲已在列表里），再拉下一页
                    while (radarLoading) await Task.Delay(150);
                    await LoadMoreRadarAsync();
                }
                else
                {
                    await LoadQqNextPageAsync();
                }
                if (qqSongs.Count > oldCount)
                {
                    for (var i = oldCount; i < qqSongs.Count; i++)
                        queueTracks.Add(MakeQqTrack(qqSongs[i]));
                    playlistAutoExtend = qqTab == "radar" ? radarHasMore : qqHasMore;
                    LogQqDebug(string.Format(Lang.F("队列续载 {0} 首，共 {1} 首"), qqSongs.Count - oldCount, queueTracks.Count));
                }
                else
                {
                    playlistAutoExtend = false;
                }
            }
            catch (Exception ex)
            {
                LogQqDebug("队列续载异常: " + ex.Message);
                playlistAutoExtend = false;
            }
        }

        /// <summary>真实输出是否正在播放；HQPlayer 请求刚发出但还没起播时不算。</summary>
        private bool PlaybackClockRunningNow =>
            UseHqOutput ? hqPrevState == 2
            : UseFoobarOutput ? fbIsPlaying
            : systemPlayer.HasFile && systemPlayer.IsPlaying;

        private long[] ReportPlaylistIds() => queueTracks
            .Where(t => t.QqSong != null && t.QqSong.Id > 0)
            .Select(t => t.QqSong!.Id)
            .Distinct()
            .Take(200)
            .ToArray();

        private static int ParseDurationSeconds(string text)
        {
            var parts = (text ?? "").Split(':');
            if (parts.Length == 3 &&
                int.TryParse(parts[0], out var hours) &&
                int.TryParse(parts[1], out var minutePart) &&
                int.TryParse(parts[2], out var secondPart))
                return Math.Max(0, hours * 3600 + minutePart * 60 + secondPart);
            if (parts.Length == 2 &&
                int.TryParse(parts[0], out var minutesOnly) &&
                int.TryParse(parts[1], out var secondsOnly))
                return Math.Max(0, minutesOnly * 60 + secondsOnly);
            return 0;
        }

        private double CurrentTrackDurationSeconds()
        {
            if (!UseHqOutput && !UseFoobarOutput &&
                systemPlayer.HasFile && systemPlayer.Length.TotalSeconds > 1)
                return systemPlayer.Length.TotalSeconds;
            if (UseFoobarOutput && fbStatus != null && fbStatus.Duration > 1)
                return fbStatus.Duration;
            if (UseHqOutput && totalDurationSeconds > 1)
                return totalDurationSeconds;
            var qqDuration = playSessionTrack?.QqSong?.Duration ?? "";
            return ParseDurationSeconds(qqDuration);
        }

        /// <summary>
        /// 曲目开始输出时建立一次播放会话。QQ 客户端在加载完成时立即写
        /// listening(0) 和「最近播放」，这里保持同样时序。
        /// </summary>
        private void BeginPlaySession(QueueTrack track)
        {
            if (playSessionActive) EndPlaySession(false);
            playSessionActive = true;
            playSessionTrack = track;
            totalDurationSeconds = ParseDurationSeconds(track.QqSong?.Duration ?? "");
            playSessionClock.Reset();
            if (PlaybackClockRunningNow) playSessionClock.Start();

            var song = track.QqSong;
            if (song == null || string.IsNullOrEmpty(song.Mid) || song.Id <= 0) return;
            var playlist = ReportPlaylistIds();
            _ = Task.Run(async () =>
            {
                try
                {
                    var ok = await qqApi.ReportPlayStartAsync(
                        song.Mid, song.Id, song.AlbumMid ?? "", playlist);
                    if (ok) LogQqDebug("播放上报: start");
                }
                catch
                {
                    // 上报是旁路，失败不影响播放
                }
            });
        }

        /// <summary>每次 UI tick 同步真实播放状态；暂停时冻结，恢复后继续累计。</summary>
        private void TickPlayReport()
        {
            if (!playSessionActive) return;
            if (PlaybackClockRunningNow)
            {
                if (!playSessionClock.IsRunning) playSessionClock.Start();
            }
            else if (playSessionClock.IsRunning)
            {
                playSessionClock.Stop();
            }
        }

        /// <summary>
        /// 切歌/停止/关闭时结算：QQ 曲目按客户端语义发 stat6。
        /// 自然播完时额外补 listening(歌曲总时长)。真实播放秒数与进度位置无关。
        /// </summary>
        private void EndPlaySession(bool completed, bool waitForReport = false)
        {
            if (!playSessionActive) return;
            playSessionClock.Stop();
            var playedSeconds = playSessionClock.Elapsed.TotalSeconds;
            var track = playSessionTrack;
            var durationSeconds = CurrentTrackDurationSeconds();
            playSessionActive = false;
            playSessionTrack = null;
            playSessionClock.Reset();
            if (track == null) return;

            var song = track.QqSong;
            if (song == null || string.IsNullOrEmpty(song.Mid) || song.Id <= 0) return;
            var playSeconds = (int)Math.Round(playedSeconds);
            var totalSeconds = Math.Max(0, (int)Math.Round(durationSeconds));
            var playlist = ReportPlaylistIds();
            var reportTask = Task.Run(async () =>
            {
                try
                {
                    var ok = await qqApi.ReportPlayEndAsync(
                        song.Mid, song.Id, song.AlbumMid ?? "",
                        playSeconds, totalSeconds, completed, playlist);
                    if (ok) LogQqDebug($"播放上报: end {playSeconds}s completed={completed}");
                }
                catch
                {
                    // 上报是旁路，失败不影响播放
                }
            });
            if (waitForReport) reportTask.Wait(TimeSpan.FromSeconds(3));
        }

        /// <summary>拖动进度时按 QQ 客户端行为补一次 listening(当前位置)。</summary>
        private void ReportPlaySeek(double positionSeconds)
        {
            if (!playSessionActive) return;
            var song = playSessionTrack?.QqSong;
            if (song == null || string.IsNullOrEmpty(song.Mid)) return;
            var positionMs = (int)Math.Min(int.MaxValue, Math.Max(0, positionSeconds) * 1000);
            var playlist = ReportPlaylistIds();
            _ = Task.Run(async () =>
            {
                try { await qqApi.ReportPlaySeekAsync(song.Mid, positionMs, playlist); }
                catch { }
            });
        }

        /// <summary>
        /// 文件损坏/输出失败时的受控跳歌。正常情况下用户偶尔跳过一两首没关系，
        /// 但如果整段缓存都放不出来，连续跳 6 首就停下并提示，避免队列被瞬间跑完。
        /// </summary>
        private async Task SkipBrokenTrackAsync(string reason)
        {
            var now = DateTime.UtcNow;
            if (skipStreakStart == DateTime.MinValue ||
                (now - skipStreakStart).TotalSeconds > 30)
            {
                skipStreakStart = now;
                consecutiveSkipCount = 0;
            }
            consecutiveSkipCount++;
            if (consecutiveSkipCount > 6)
            {
                LogQqDebug($"连续 {consecutiveSkipCount} 首无法播放，停止自动切歌：{reason}");
                consecutiveSkipCount = 0;
                skipStreakStart = DateTime.MinValue;
                SetPlaying(false);
                SetStatus(Lang.T("连续多首无法播放，已停止自动切歌"));
                try { hqPlayer.Stop(); } catch { }
                return;
            }
            LogQqDebug($"跳过无法播放的曲目（{consecutiveSkipCount}/6）：{reason}");
            await Task.Delay(120);
            await PlayNextQueueAsync(automatic: true, force: true);
        }

        private async Task PlayQueueTrackAsync(QueueTrack track)
        {
            EndPlaySession(false);
            try
            {
                if (!IsPlayableAudioFile(track.Path) ||
                    (UseHqOutput && !IsHqPlayableAudioFile(track.Path)))
                {
                    SetStatus(string.Format(Lang.F("文件格式异常，跳过：{0}"), Path.GetFileName(track.Path)));
                    LogQqDebug("非音频文件，跳过: " + track.Path);
                    await SkipBrokenTrackAsync("文件格式异常: " + track.Path);
                    return;
                }
                if (UseHqOutput)
                {
                    if (!await Task.Run(() => hqPlayer.PlayFile(track.Path)))
                    {
                        SetStatus(Lang.T("HQPlayer 播放失败：请确认 HQPlayer 已启动、输出设置正确"));
                        LogQqDebug("HQPlayer PlayFile 失败: " + track.Path);
                        await SkipBrokenTrackAsync("HQPlayer PlayFile 失败: " + track.Path);
                        return;
                    }
                    hqIsPlaying = true;
                    hqPrevState = -1;
                    ResetHqTrackProgress();
                    lastHqPoll = DateTime.MinValue;
                    hqPlayRequestTime = DateTime.UtcNow;
                    hqAwaitStart = true;
                }
                else if (UseFoobarOutput)
                {
                    if (!await PlayViaFoobarAsync(track.Path))
                    {
                        await SkipBrokenTrackAsync("Foobar2000 播放失败: " + track.Path);
                        return;
                    }
                }
                else
                {
                    systemPlayer.Play(track.Path);
                }
                isPlaying = true;
                consecutiveSkipCount = 0;
                skipStreakStart = DateTime.MinValue;
                SyncPlayIcon();
                BeginPlaySession(track);
                if (track.QqSong != null)
                {
                    UpdateNowPlayingInfo(track.QqSong.Title, track.QqSong.Singer, track.Source);
                    ShowNoLyrics();
                    ClearQqCover();
                    _ = LoadQqSongMetaAsync(track.QqSong);
                }
                else
                {
                    UpdateNowPlayingInfo(track.Title, track.Singer, track.Source);
                }
                SetStatus(UseHqOutput
                    ? $"HQPlayer 播放：{Path.GetFileName(track.Path)}"
                    : string.Format(Lang.F("播放：{0}"), Path.GetFileName(track.Path)));
            }
            catch (Exception ex)
            {
                LogQqDebug("播放异常: " + ex);
                await SkipBrokenTrackAsync("播放异常: " + ex.Message);
            }
        }

        /// <summary>校验文件头是否为可播放音频（排除 QMC 加密残留等非法文件）。</summary>
        private static bool IsPlayableAudioFile(string path)
        {
            try
            {
                using var fs = File.OpenRead(path);
                  var head = new byte[16];
                  var n = fs.Read(head, 0, head.Length);
                  if (n < 4) return false;
                  if (head[0] == 0x66 && head[1] == 0x4C && head[2] == 0x61 && head[3] == 0x43) return true; // fLaC
                  if (head[0] == 0x49 && head[1] == 0x44 && head[2] == 0x33) return true; // ID3 (MP3)
                  if (head[0] == 0xFF && (head[1] & 0xE0) == 0xE0) return true; // MP3
                  if (head[0] == 0x4F && head[1] == 0x67 && head[2] == 0x67 && head[3] == 0x53) return true; // OggS
                if (n >= 12 && head[4] == 0x66 && head[5] == 0x74 && head[6] == 0x79 && head[7] == 0x70) return true; // ftyp (m4a)
                if (head[0] == 0x52 && head[1] == 0x49 && head[2] == 0x46 && head[3] == 0x46) return true; // RIFF (wav/aiff)
                if (head[0] == 0x44 && head[1] == 0x53 && head[2] == 0x44 && head[3] == 0x20) return true; // DSD (dsf)
                if (head[0] == 0x46 && head[1] == 0x52 && head[2] == 0x4D && head[3] == 0x38) return true; // FRM8 (dff)
                return false;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>HQPlayer 不支持的容器（Ogg/Vorbis、M4A/AAC）在选择 HQPlayer 输出时直接跳过。</summary>
        private static bool IsHqPlayableAudioFile(string path)
        {
            try
            {
                using var fs = File.OpenRead(path);
                  var head = new byte[16];
                  var n = fs.Read(head, 0, head.Length);
                  if (n < 4) return false;
                  if (head[0] == 0x66 && head[1] == 0x4C && head[2] == 0x61 && head[3] == 0x43) return true; // fLaC
                  if (head[0] == 0x49 && head[1] == 0x44 && head[2] == 0x33) return true; // ID3 (MP3)
                  if (head[0] == 0xFF && (head[1] & 0xE0) == 0xE0) return true; // MP3
                  if (head[0] == 0x52 && head[1] == 0x49 && head[2] == 0x46 && head[3] == 0x46) return true; // RIFF (wav/aiff)
                if (head[0] == 0x44 && head[1] == 0x53 && head[2] == 0x44 && head[3] == 0x20) return true; // DSD (dsf)
                if (head[0] == 0x46 && head[1] == 0x52 && head[2] == 0x4D && head[3] == 0x38) return true; // FRM8 (dff)
                return false;
            }
            catch
            {
                return false;
              }
          }

          /// <summary>检测文件内容是否为 MP3（带或不带 ID3 标签）。</summary>
          private static bool IsMp3Content(string path)
          {
              try
              {
                  using var fs = File.OpenRead(path);
                  var head = new byte[4];
                  var n = fs.Read(head, 0, head.Length);
                  if (n < 2) return false;
                  if (head[0] == 0x49 && head[1] == 0x44 && head[2] == 0x33) return true; // ID3
                  return head[0] == 0xFF && (head[1] & 0xE0) == 0xE0; // MP3 帧头
              }
              catch
              {
                  return false;
              }
          }

          /// <summary>缓存相邻歌曲：先快速标记已缓存的上一首/下一首，再补下载缺失的（先下一首，再上一首）。</summary>
        private async Task CacheAdjacentTracksAsync()
        {
            if (cacheBusy) return;
            cacheBusy = true;
            try
            {
                var baseIdx = currentQueueIndex;
                var ahead = Math.Max(1, settings.PrecacheCount); // 提前缓存的下一首数量
                // 先快速打标：接下来 ahead 首 + 上一首只要有缓存文件就显示「已缓存」
                for (var k = 1; k <= ahead; k++) MarkCachedIfReady(baseIdx + k);
                MarkCachedIfReady(baseIdx - 1);
                // 补下载缺失的：按顺序先缓存 ahead 首下一首（串行避免抢占带宽），再缓存上一首；
                // 期间用户切歌则中止（新的一次 CacheAdjacentTracksAsync 会重新规划）
                for (var k = 1; k <= ahead; k++)
                {
                    await CacheOneAsync(baseIdx + k);
                    if (currentQueueIndex != baseIdx) return;
                }
                if (currentQueueIndex == baseIdx)
                    await CacheOneAsync(baseIdx - 1);
            }
            finally
            {
                cacheBusy = false;
            }
        }

        /// <summary>相邻项若已有缓存文件则直接打上「已缓存」标记。</summary>
        private void MarkCachedIfReady(int idx)
        {
            if (idx < 0 || idx >= queueTracks.Count) return;
            var t = queueTracks[idx];
            if (string.IsNullOrEmpty(t.QqMid) || idx == currentQueueIndex) return;
            if (!string.IsNullOrEmpty(t.Path) && File.Exists(t.Path))
            {
                t.CacheState = Lang.T("已缓存");
            }
            else
            {
                var cf = FindCachedFile(t.QqMid);
                if (cf != null)
                {
                    t.Path = cf;
                    ApplyCachedInfo(t, cf);
                    t.CacheState = Lang.T("已缓存");
                }
            }
        }

        private async Task CacheOneAsync(int idx)
        {
            if (idx < 0 || idx >= queueTracks.Count) return;
            var track = queueTracks[idx];
            if (string.IsNullOrEmpty(track.QqMid)) return;
            if (idx == currentQueueIndex) return; // 当前播放项不标缓存

            // 已有有效文件：标记为已缓存（供回退），不重复下载
            if (!string.IsNullOrEmpty(track.Path) && File.Exists(track.Path))
            {
                track.CacheState = Lang.T("已缓存");
                return;
            }

            // 命中缓存文件（文件名带 mid 前缀）直接标记，不重复下载
            var cachedFile = FindCachedFile(track.QqMid);
            if (cachedFile != null)
            {
                var t0 = queueTracks.FirstOrDefault(t => !string.IsNullOrEmpty(t.QqMid) && t.QqMid == track.QqMid) ?? track;
                t0.Path = cachedFile;
                ApplyCachedInfo(t0, cachedFile);
                t0.CacheState = Lang.T("已缓存");
                return;
            }

            LogQqDebug(string.Format(Lang.F("预缓存: {0}"), track.Title));
            var result = await DownloadQqSongAsync(track.QqSong!, track);
            if (result != null)
            {
                var target = queueTracks.FirstOrDefault(t => !string.IsNullOrEmpty(t.QqMid) && t.QqMid == track.QqMid) ?? track;
                var curIdx = queueTracks.IndexOf(target);
                // 下载期间播放可能已推进或队列已被替换（curIdx < 0）：不再处于当前/相邻位置则视为过时，删除文件
                var span = Math.Max(1, settings.PrecacheCount) + 1;
                var near = curIdx >= 0 && (curIdx == currentQueueIndex || Math.Abs(curIdx - currentQueueIndex) <= span);
                if (near)
                {
                    target.Path = result.Value.File;
                    target.QualityName = result.Value.QualityName;
                    target.Source = QqSourcePrefix + target.QualityName;
                    target.CacheState = Lang.T("已缓存");
                    EnforceCacheLimit();
                    LogQqDebug(string.Format(Lang.F("预缓存完成: {0}"), Path.GetFileName(target.Path)));
                }
                else
                {
                    try { if (File.Exists(result.Value.File)) File.Delete(result.Value.File); } catch { }
                    LogQqDebug(string.Format(Lang.F("预缓存已过时，删除: {0}"), Path.GetFileName(result.Value.File)));
                }
            }
        }

        /// <summary>下载 QQ 歌曲到缓存目录并解密，返回 (文件路径, 音质描述)。失败返回 null。</summary>
        /// <remarks>按音质档位循环：同 mid 并发请求复用同一次下载任务；仅在确认存在 Hi-Res 时请求 RSM1。</remarks>
        private async Task<(string File, string QualityName)?> DownloadQqSongAsync(QqSongItem song, QueueTrack? progressTrack)
        {
            if (string.IsNullOrEmpty(song.Mid))
                return await DownloadQqSongCoreAsync(song, progressTrack);

            if (inflightDownloads.TryGetValue(song.Mid, out var existing))
                return await existing;

            var task = DownloadQqSongCoreAsync(song, progressTrack);
            var registered = inflightDownloads.GetOrAdd(song.Mid, task);
            if (!ReferenceEquals(registered, task))
                return await registered;

            try
            {
                return await task;
            }
            finally
            {
                inflightDownloads.TryRemove(new KeyValuePair<string, Task<(string File, string QualityName)?>>(song.Mid, task));
            }
        }

        private async Task<(string File, string QualityName)?> DownloadQqSongCoreAsync(QqSongItem song, QueueTrack? progressTrack)
        {
            // 音质档（白名单）：Hi-Res=RSM1 加密FLAC(26, 原生96k/24bit) > 无损=F000 FLAC(7) > 普通=MP3 320(12) > 标准=MP3 128(13)
            // （不用 OGG640：HQPlayer 不支持 Ogg/Vorbis，下载了也放不了）
            // 禁选一切升频/营销档：AI00 臻品母带(1)、DTS(0)、臻品音质(2)、全景声(3/4)、杜比(5)、NAC(6)、360空间音频
            var (chain, chainNames) = QqApiQualityCombo.SelectedIndex switch
            {
                0 => (new[] { 26, 7, 12, 13 }, new[] { "Hi-Res", "无损", "普通", "标准" }),
                1 => (new[] { 7, 12, 13 }, new[] { "无损", "普通", "标准" }),
                _ => (new[] { 12, 13 }, new[] { "普通", "标准" })
            };
            LogQqDebug(string.Format(Lang.F("QQ 获取音源: {0} / {1} / mid={2}"), song.Title, song.Singer, song.Mid));
            if (QqApiQualityCombo.SelectedIndex == 0 && !song.HasFileMeta)
                await qqApi.PopulateSongFileMetaAsync(song);

            for (var attempt = 0; attempt < 2; attempt++)
            {
                for (var i = 0; i < chain.Length; i++)
                {
                    if (chain[i] == 26 && song.HasFileMeta && !song.HasHiRes)
                    {
                        LogQqDebug("跳过 Hi-Res（元数据无 Hi-Res 音源）: " + song.Title);
                        continue;
                    }
                    if (chain[i] == 7 && song.HasFileMeta && !song.HasHiRes && song.SizeFlac == 0)
                    {
                        LogQqDebug("跳过无损（元数据无 FLAC 音源）: " + song.Title);
                        continue;
                    }
                    SetStatus(string.Format(Lang.F("QQ 获取音源…（{0}）"), song.Title));
                    SongUrlResult? urlInfo;
                    try
                    {
                        urlInfo = await qqApi.GetSongUrlAsync(song.Mid, chain[i], song.MediaMid);
                    }
                    catch (Exception ex)
                    {
                        LogQqDebug(string.Format(Lang.F("音质 {0} 获取异常: {1}"), chainNames[i], ex.Message));
                        continue;
                    }
                    if (urlInfo == null)
                    {
                        LogQqDebug(string.Format(Lang.F("音质 {0} 不可用，尝试下一档"), chainNames[i]));
                        continue;
                    }
                    var result = await TryDownloadQualityAsync(song, urlInfo, chainNames[i], progressTrack);
                    if (result != null)
                        return result;
                    LogQqDebug(string.Format(Lang.F("音质 {0} 下载失败，尝试下一档"), chainNames[i]));
                }
                if (!qqApi.IsLoggedIn)
                {
                    LogQqDebug("未登录 QQ，无法获取音源，请先在设置中登录");
                    break;
                }
                // 音源全空或全部失败常见原因是登录凭证过期（接口返回 code=0 但 purl 为空，
                // 不会触发 401 自动刷新）：刷新一次凭证后重试整条音质链。
                LogQqDebug("音源全空或全部失败，刷新登录凭证后重试");
                if (!await qqApi.TryRefreshAsync())
                    break;
            }
            LogQqDebug(string.Format(Lang.F("API 音源全部失败: {0}"), song.Mid));
            if (progressTrack != null) HideQueueRowProgress(progressTrack);
            return null;
        }

        /// <summary>按指定音质下载、解密并缓存 QQ 歌曲；失败返回 null（由调用方降级下一档）。</summary>
        private async Task<(string File, string QualityName)?> TryDownloadQualityAsync(
            QqSongItem song, SongUrlResult urlInfo, string qualityName, QueueTrack? progressTrack)
        {
            try
            {
                LogQqDebug(string.Format(Lang.F("API 音源: {0}"), urlInfo.Filename));
                var streamUrl = urlInfo.Purl.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                    ? urlInfo.Purl
                    : "https://dl.stream.qqmusic.qq.com/" + urlInfo.Purl;

                SetStatus(string.Format(Lang.F("QQ 下载中…（{0}）"), song.Title));
                if (progressTrack != null)
                    ShowQqRowProgress(song, 0);
                if (progressTrack != null)
                    ShowQueueRowProgress(progressTrack, 0);
                byte[]? bytes;
                try
                {
                    bytes = await qqApi.DownloadSegmentedAsync(streamUrl, progress: (done, total) =>
                    {
                        if (total <= 0) return;
                        var percent = Math.Min(1.0, done / (double)total);
                        lock (qqDownloadProgress) qqDownloadProgress[song.Mid] = percent;
                        var track = progressTrack;
                        _ = Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
                        {
                            try
                            {
                                if (track != null)
                                {
                                    track.DownloadProgress = percent;
                                    ShowQueueRowProgress(track, percent);
                                }
                                UpdateQqRowProgress(song, percent);
                            }
                            catch { }
                        }));
                    });
                }
                catch
                {
                    if (progressTrack != null)
                    {
                        HideQqRowProgress();
                        HideQueueRowProgress(progressTrack);
                    }
                    throw;
                }
                if (bytes == null || bytes.Length == 0)
                {
                    if (progressTrack != null)
                    {
                        HideQqRowProgress();
                        HideQueueRowProgress(progressTrack);
                    }
                    LogQqDebug("API 音频下载为空");
                    return null;
                }
                LogQqDebug(string.Format(Lang.F("下载完成: {0} 字节"), bytes.Length));
                lock (qqDownloadProgress) qqDownloadProgress.Remove(song.Mid);
                if (progressTrack != null)
                {
                    progressTrack.DownloadProgress = 1.0;
                    _ = Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
                    {
                        try { UpdateQqRowProgress(song, 1.0); }
                        catch { }
                    }));
                    _ = DelayHideQqRowProgressAsync(300, song);
                    ShowQueueRowProgress(progressTrack, 1.0);
                    _ = HideQueueRowProgressDelayedAsync(progressTrack, 300);
                }

                var dot = urlInfo.Filename.LastIndexOf('.');
                var ext = dot >= 0 ? urlInfo.Filename[(dot + 1)..] : "mp3";
                var isHires = urlInfo.Filename.Contains("RSM1", StringComparison.OrdinalIgnoreCase);
                var needPythonDecrypt = isHires;
                if (!isHires)
                {
                    var dec = QQMusicDownloader.MaybeDecrypt(bytes, ext);
                    if (dec != null)
                    {
                        bytes = dec.Value.data;
                        ext = dec.Value.ext;
                    }
                    else if (QQMusicDownloader.LooksEncrypted(bytes))
                        needPythonDecrypt = true;
                }
                if (needPythonDecrypt)
                {
                    // Hi-Res RSM1 裸数据会被 MaybeDecrypt 的 mgg 探测误判成假 OGG，必须跳过 QMC 探测，
                    // 用 CgiGetEDownUrl 获取 ekey 拼接（PcV1Legacy）后交给 qmc_decrypt.py（纯 Python）离线解密
                    LogQqDebug("QMC 常规解密不可用，走 ekey + 内置 Python 解密: " + song.Title);
                    var tmpMflac = Path.Combine(CacheDir, $"{song.Mid}_{DateTime.Now:HHmmssfff}.tmp.mflac");
                    var tmpOutDir = Path.Combine(CacheDir, $"tmpdec_{DateTime.Now:HHmmssfff}");
                    Directory.CreateDirectory(tmpOutDir);
                    await File.WriteAllBytesAsync(tmpMflac, bytes);
                    // 裸数据版（无内嵌 ekey）：从 CgiGetEDownUrl 获取 ekey 拼接到文件尾（PcV1Legacy），再离线解密
                    var ekey = await qqApi.GetEkeyAsync(song.Mid, song.MediaMid);
                    if (!string.IsNullOrEmpty(ekey))
                    {
                        await File.AppendAllTextAsync(tmpMflac, ekey);
                        var pad = (4 - ekey.Length % 4) % 4;
                        using (var fs = new FileStream(tmpMflac, FileMode.Append))
                        {
                            fs.Write(new byte[pad], 0, pad);
                        // 长度字段必须含填充字节：qmc_decrypt 会按这个长度从尾部反向切片，
                        // 只写 ekey.Length 会在 pad>0 时把 ekey 开头裁掉几个字符
                        fs.Write(BitConverter.GetBytes(ekey.Length + pad), 0, 4);
                        }
                        LogQqDebug(string.Format(Lang.F("已拼接 ekey({0} 字符)"), ekey.Length));
                    }
                    var pyOut = await Task.Run(() => TryDecryptMflacPython(tmpMflac, tmpOutDir));
                    try { File.Delete(tmpMflac); } catch { }
                    if (pyOut != null)
                    {
                        bytes = await File.ReadAllBytesAsync(pyOut);
                        ext = "flac";
                        LogQqDebug(string.Format(Lang.F("Python 解密成功: {0} ({1} 字节)"), Path.GetFileName(pyOut), bytes.Length));
                        try { Directory.Delete(tmpOutDir, true); } catch { }
                    }
                    else
                    {
                        LogQqDebug("下载文件仍为加密格式（解密失败），跳过: " + song.Title);
                        if (progressTrack != null) HideQueueRowProgress(progressTrack);
                        try { Directory.Delete(tmpOutDir, true); } catch { }
                        return null;
                    }
                }

                // 在解密完成后再解析音频头信息，避免在密文里误撞出假 MP3 帧头导致音质显示错乱
                var audioInfo = QqApiClient.ParseAudioInfo(bytes, "." + ext);
                if (!string.IsNullOrEmpty(audioInfo))
                {
                    qualityName = ClassifyQualityName(audioInfo, qualityName);
                    qualityName += " · " + audioInfo;
                    LogQqDebug(string.Format(Lang.F("实际音质: {0}"), audioInfo));
                }

                Directory.CreateDirectory(CacheDir);
                // OGG（Vorbis）HQPlayer 不支持：用便携 Python + soundfile 转成 FLAC 再缓存，来源信息仍保留 OGG 标注
                if (ext.Equals("ogg", StringComparison.OrdinalIgnoreCase))
                {
                    var tmpOgg = Path.Combine(CacheDir, $"{song.Mid}_{DateTime.Now:HHmmssfff}.tmp.ogg");
                    await File.WriteAllBytesAsync(tmpOgg, bytes);
                    var flacFile = Path.Combine(CacheDir, $"{song.Mid}_{SanitizeFileName(song.Title)}.flac");
                    var converted = await Task.Run(() => TryConvertOggToFlac(tmpOgg, flacFile));
                    try { File.Delete(tmpOgg); } catch { }
                    if (converted)
                    {
                        LogQqDebug(string.Format(Lang.F("OGG 已转 FLAC（HQPlayer 可播）: {0}"), Path.GetFileName(flacFile)));
                        RemoveLowerQualitySiblings(CacheDir, song.Mid, flacFile);
                        await TagDownloadedFileAsync(flacFile, song);
                        return (flacFile, qualityName);
                    }
                    LogQqDebug("OGG 转 FLAC 失败，保留原文件: " + song.Title);
                    var oggFile = Path.Combine(CacheDir, $"{song.Mid}_{SanitizeFileName(song.Title)}.ogg");
                    await File.WriteAllBytesAsync(oggFile, bytes);
                    RemoveLowerQualitySiblings(CacheDir, song.Mid, oggFile);
                    await TagDownloadedFileAsync(oggFile, song);
                    return (oggFile, qualityName);
                }
                var file = Path.Combine(CacheDir, $"{song.Mid}_{SanitizeFileName(song.Title)}.{ext}");
                var tmpOut = Path.Combine(CacheDir, $"{song.Mid}_{DateTime.Now:HHmmssfff}.tmp.{ext}");
                await File.WriteAllBytesAsync(tmpOut, bytes);
                File.Move(tmpOut, file, overwrite: true);
                LogQqDebug(string.Format(Lang.F("已缓存: {0} ({1} 字节)"), file, bytes.Length));
                // 之前降级下载留下的低音质副本（比如 mp3）要删掉，否则下次缓存命中会挑到旧的
                RemoveLowerQualitySiblings(CacheDir, song.Mid, file);
                await TagDownloadedFileAsync(file, song);
                return (file, qualityName);
            }
            catch (Exception ex)
            {
                LogQqDebug("QQ 下载异常: " + ex);
                if (progressTrack != null) HideQueueRowProgress(progressTrack);
                return null;
            }
        }

        /// <summary>用随包便携 Python + soundfile 把 OGG/Vorbis 转成 FLAC（无损，HQPlayer 可播放）。</summary>
        private static bool TryConvertOggToFlac(string oggPath, string flacPath)
        {
            try
            {
                var root = Path.Combine(AppContext.BaseDirectory, "qqapi");
                var python = Path.Combine(root, "python", "python.exe");
                if (!File.Exists(python))
                    python = Path.Combine(root, "venv", "Scripts", "python.exe");
                var script = Path.Combine(root, "app", "ogg2flac.py");
                if (!File.Exists(python) || !File.Exists(script))
                    return false;
                using var proc = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = python,
                        Arguments = $"\"{script}\" \"{oggPath}\" \"{flacPath}\"",
                        UseShellExecute = false,
                        CreateNoWindow = true
                    }
                };
                if (!proc.Start())
                    return false;
                if (!proc.WaitForExit(60000))
                {
                    try { proc.Kill(); } catch { }
                    return false;
                }
                return File.Exists(flacPath) && new FileInfo(flacPath).Length > 44;
            }
            catch
            {
                try { if (File.Exists(flacPath)) File.Delete(flacPath); } catch { }
                return false;
            }
        }

        /// <summary>用随包便携 Python + qmc_decrypt.py 离线解密 mflac（支持内嵌 ekey 的旧版 Hi-Res 文件）。
        /// 返回解密后的文件路径；失败返回 null。</summary>
        private static string? TryDecryptMflacPython(string srcPath, string outDir)
        {
            try
            {
                var root = Path.Combine(AppContext.BaseDirectory, "qqapi");
                var python = Path.Combine(root, "python", "python.exe");
                if (!File.Exists(python))
                    python = Path.Combine(root, "venv", "Scripts", "python.exe");
                var script = Path.Combine(root, "app", "qmc_decrypt.py");
                if (!File.Exists(python) || !File.Exists(script))
                {
                    LogQqDebug("缺少 qmc_decrypt.py，无法解密 mflac");
                    return null;
                }
                using var proc = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = python,
                        Arguments = $"\"{script}\" \"{srcPath}\" -o \"{outDir}\" -f",
                        UseShellExecute = false,
                        CreateNoWindow = true
                    }
                };
                if (!proc.Start())
                    return null;
                if (!proc.WaitForExit(60000))
                {
                    try { proc.Kill(); } catch { }
                    return null;
                }
                var name = Path.GetFileNameWithoutExtension(srcPath) + ".flac";
                var dst = Path.Combine(outDir, name);
                return File.Exists(dst) && new FileInfo(dst).Length > 44 ? dst : null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>按实际音频信息归类档位：FLAC>48k=Hi-Res；FLAC≤48k=无损；MP3=普通。</summary>
        private static string ClassifyQualityName(string audioInfo, string fallback)
        {
            if (audioInfo.StartsWith("FLAC", StringComparison.Ordinal))
            {
                var idx = audioInfo.IndexOf("Hz", StringComparison.Ordinal);
                if (idx > 5 && int.TryParse(audioInfo.AsSpan(5, idx - 5).Trim(), out var rate))
                    return rate > 48000 ? "Hi-Res" : "无损";
                return "无损";
            }
            if (audioInfo.StartsWith("MP3", StringComparison.Ordinal))
                return "普通";
            return fallback;
        }

        /// <summary>缓存命中时从文件头解析音质（码率/声道），显示到来源角标。</summary>
        private void ApplyCachedInfo(QueueTrack track, string path)
        {
            try
            {
                using var fs = File.OpenRead(path);
                var readLen = 65536;
                var head10 = new byte[10];
                if (fs.Read(head10, 0, 10) == 10 &&
                    head10[0] == (byte)'I' && head10[1] == (byte)'D' && head10[2] == (byte)'3')
                {
                    var id3Size = ((head10[6] & 0x7F) << 21) | ((head10[7] & 0x7F) << 14)
                                | ((head10[8] & 0x7F) << 7) | (head10[9] & 0x7F);
                    // 内嵌高清封面常让 ID3v2 超过 64KB，按标签长度补足读取缓冲以免只识别成 "MP3"
                    readLen = Math.Clamp(10 + id3Size + 16384, 65536, 2 * 1024 * 1024);
                }
                fs.Position = 0;
                var head = new byte[readLen];
                var totalRead = 0;
                while (totalRead < head.Length)
                {
                    var n = fs.Read(head, totalRead, head.Length - totalRead);
                    if (n <= 0) break;
                    totalRead += n;
                }
                if (totalRead < head.Length) Array.Resize(ref head, totalRead);
                var info = QqApiClient.ParseAudioInfo(head, path);
                LogQqDebug(string.Format("缓存音质: {0} -> {1}", Path.GetFileName(path), info ?? "无法识别"));
                if (!string.IsNullOrEmpty(info) && !track.Source.Contains(info))
                {
                    track.QualityName = info;
                    track.Source = QqSourcePrefix + info;
                }
            }
            catch { }
        }

        /// <summary>下载专辑封面（按 albumMid 缓存，500 图失败再退 300）。</summary>
        private async Task<byte[]?> GetCoverBytesAsync(QqSongItem song)
        {
            var mid = song.AlbumMid;
            if (string.IsNullOrWhiteSpace(mid)) return null;
            if (coverBytesCache.TryGetValue(mid, out var cached)) return cached;

            var bytes = await qqApi.DownloadImageAsync(
                $"https://y.gtimg.cn/music/photo_new/T002R500x500M000{mid}.jpg");
            if (bytes == null)
                bytes = await qqApi.DownloadImageAsync(
                    $"https://y.gtimg.cn/music/photo_new/T002R300x300M000{mid}.jpg");
            coverBytesCache[mid] = bytes;
            // 长期挂机听不同专辑时，封面缓存不能无限增长。
            const int maxCachedCovers = 64;
            if (coverBytesCache.Count > maxCachedCovers)
            {
                foreach (var key in coverBytesCache.Keys
                             .Take(coverBytesCache.Count - maxCachedCovers))
                    coverBytesCache.TryRemove(key, out _);
            }
            return bytes;
        }

        /// <summary>给刚下载的文件写入标题/歌手/专辑和封面；失败不影响播放。</summary>
        private async Task TagDownloadedFileAsync(string file, QqSongItem song)
        {
            try
            {
                var cover = await GetCoverBytesAsync(song);
                var ok = await Task.Run(() => AudioTagger.Tag(file, song, cover));
                LogQqDebug(string.Format("元数据{0}: {1}{2}",
                    ok ? "已写入" : "写入失败",
                    Path.GetFileName(file),
                    cover != null ? "（含封面）" : "（无封面）"));
            }
            catch (Exception ex)
            {
                LogQqDebug("元数据写入异常: " + ex.Message);
            }
        }

        /// <summary>按歌曲 Mid 查找缓存目录中已下载的文件（文件名格式 {mid}_{标题}）。</summary>
        private string? FindCachedFile(string mid)
        {
            if (string.IsNullOrEmpty(mid)) return null;
            try
            {
                var prefix = mid + "_";
                string? best = null;
                var bestRank = -1;
                foreach (var f in Directory.GetFiles(CacheDir))
                {
                    var file = f;
                    var name = Path.GetFileName(file);
                    if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                    // 下载中断留下的临时文件不能当缓存
                    if (name.Contains(".tmp.", StringComparison.OrdinalIgnoreCase)) continue;
                    var ext = Path.GetExtension(file);
                    // 旧版本曾把带 ID3 标签的 MP3 误判成 OGG 缓存（内容实为 MP3）：
                    // 检测内容后改名为 .mp3 修正，避免系统播放器按 OGG 解码失败。
                    if (ext.Equals(".ogg", StringComparison.OrdinalIgnoreCase) && IsMp3Content(f))
                    {
                        var mp3 = Path.ChangeExtension(f, ".mp3");
                        try
                        {
                            File.Move(file, mp3);
                            file = mp3;
                            ext = ".mp3";
                        }
                        catch
                        {
                            continue; // 改名失败视为无效缓存，跳过
                        }
                    }
                    // HQPlayer 输出忽略 OGG 缓存（旧版本下载的 OGG640 环绕档，HQPlayer 播放不了），
                    // 命中时走新音质链重新下载（F000 FLAC > MP3 320）
                    if (UseHqOutput && ext.Equals(".ogg", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var rank = CacheQualityRank(file);
                    if (rank <= 0) continue;
                    if (rank > bestRank)
                    {
                        bestRank = rank;
                        best = file;
                    }
                }
                if (best != null)
                {
                    // 同一首歌可能同时留着早期降级下载的 mp3 和后来的 flac，务必挑最好的那个，
                    // 否则界面会显示 mp3 的码率、HQPlayer 也会收到低音质文件
                    LogQqDebug(string.Format("缓存命中: {0} (rank {1})",
                        Path.GetFileName(best), bestRank));
                }
                return best;
            }
            catch { }
            return null;
        }

        /// <summary>
        /// 缓存文件音质排序：FLAC > 有损 > OGG；同为 FLAC 时采样率高的优先（96k Hi-Res &gt; 44.1k）。
        /// 只用于「同一首歌存在多份缓存时挑哪份」，不参与是否重新下载的判断。
        /// </summary>
        private static int CacheQualityRank(string path)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            var rank = ext switch
            {
                ".flac" => 300000,
                ".m4a" or ".mp4" or ".aac" => 200000,
                ".mp3" or ".mp2" => 100000,
                ".ogg" => 50000,
                _ => 0
            };
            if (rank == 0) return 0;
            if (ext != ".flac") return rank;
            try
            {
                using var fs = File.OpenRead(path);
                var head = new byte[64 * 1024];
                var n = fs.Read(head, 0, head.Length);
                var rate = QqApiClient.GetFlacSampleRate(head, n);
                return rank + Math.Clamp(rate / 100, 0, 1999); // 96000 -> +960
            }
            catch
            {
                return rank;
            }
        }

        /// <summary>
        /// 同一首歌成功保存了更高质量的文件后，删掉缓存里更低质量的旧副本。
        /// 不做反向删除：新版降级到 mp3 时不能把已有的 flac 删掉。
        /// </summary>
        private static void RemoveLowerQualitySiblings(string dir, string mid, string keepPath)
        {
            if (string.IsNullOrEmpty(mid)) return;
            try
            {
                var keepRank = CacheQualityRank(keepPath);
                foreach (var f in Directory.GetFiles(dir, mid + "_*"))
                {
                    if (string.Equals(f, keepPath, StringComparison.OrdinalIgnoreCase)) continue;
                    if (Path.GetFileName(f).Contains(".tmp.", StringComparison.OrdinalIgnoreCase)) continue;
                    if (CacheQualityRank(f) >= keepRank) continue;
                    try { File.Delete(f); } catch { }
                }
            }
            catch { }
        }

        /// <summary>按 Buffer 设置清理缓存目录中过旧文件（保留当前播放文件）。</summary>
        private void EnforceCacheLimit()
        {
            try
            {
                Directory.CreateDirectory(CacheDir);
                var limitMb = settings.BufferOption switch
                {
                    0 => 256,
                    2 => 1024,
                    3 => settings.CustomBufferMb > 0 ? settings.CustomBufferMb : 512,
                    _ => 512
                };
                var limitBytes = (long)limitMb * 1024 * 1024;
                // 保护当前正在播放及紧邻的已预缓存曲目，避免刚预缓存好下一首就被上限清理删掉
                var protectedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (currentQueueIndex >= 0 && currentQueueIndex < queueTracks.Count)
                {
                    var ahead = Math.Max(1, settings.PrecacheCount);
                    var startIdx = Math.Max(0, currentQueueIndex - 1);
                    var endIdx = Math.Min(queueTracks.Count - 1, currentQueueIndex + ahead);
                    for (var idx = startIdx; idx <= endIdx; idx++)
                    {
                        var p = queueTracks[idx].Path;
                        if (!string.IsNullOrEmpty(p))
                            protectedPaths.Add(p);
                    }
                }
                var files = Directory.GetFiles(CacheDir)
                    .Where(f => !protectedPaths.Contains(f))
                    .OrderBy(f => File.GetLastWriteTimeUtc(f))
                    .ToList();
                long total = files.Sum(f => new FileInfo(f).Length);

                // 按曲数清理：和容量上限是两种独立模式，不能被「未超容量」提前 break
                if (settings.CacheCountMode == 1)
                {
                    var keep = settings.CacheCount > 0 ? settings.CacheCount : 5;
                    while (files.Count > keep)
                    {
                        var oldest = files[0];
                        files.RemoveAt(0);
                        try
                        {
                            File.Delete(oldest);
                            LogQqDebug(string.Format(Lang.F("缓存超数，删除: {0}"), Path.GetFileName(oldest)));
                        }
                        catch { }
                    }
                    return;
                }

                // 按容量清理：files 已按写入时间升序，从最旧的开始删
                foreach (var f in files)
                {
                    if (total <= limitBytes) break;
                    try
                    {
                        var len = new FileInfo(f).Length;
                        File.Delete(f);
                        total -= len;
                        LogQqDebug(string.Format(Lang.F("缓存超限，删除: {0}"), Path.GetFileName(f)));
                    }
                    catch { }
                }
            }
            catch { }
        }

        /// <summary>分页拉取当前 QQ 列表全量（随机/整单播放用），按真实返回页大小补齐避免尾部被截断。</summary>
        private async Task<List<QqSongItem>> LoadEntireQqListAsync()
        {
            // 无限推荐/每日推荐：直接使用完整未过滤列表，无需重新分页
            if (qqTab == "radar" || qqTab == "daily30")
                return qqSongsFull.Count > 0 ? new List<QqSongItem>(qqSongsFull) : new List<QqSongItem>(qqSongs);
            // 专辑/歌单/收藏若已全量加载完，直接复用内存中的完整列表
            if ((qqTab == "album" || qqTab == "fav" || qqTab == "playlists") &&
                !qqHasMore && qqSongsFull.Count > 0 && (qqListTotal <= 0 || qqSongsFull.Count >= qqListTotal))
            {
                var cached = new List<QqSongItem>(qqSongsFull);
                if (qqTab == "album") SortAlbumSongs(cached);
                return cached;
            }
            var all = new List<QqSongItem>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                const int requestNum = 100;
                var first = await FetchQqPageAsync(1, requestNum);
                var songs = QqApiClient.ParseSongs(first);
                foreach (var s in songs)
                {
                    if (seen.Add(s.Mid))
                        all.Add(s);
                }
                if (songs.Count == 0)
                    return all;

                var total = GetQqTotal(first);
                var actualPageSize = Math.Max(1, songs.Count);
                if (total > all.Count)
                {
                    // 用第 1 页实际返回的条数算总页数，避免请求 200 实际只回 30/50 导致按 200 算少页而漏歌
                    var estPages = Math.Min((int)Math.Ceiling(total / (double)actualPageSize), 60);
                    SetStatus(string.Format(Lang.F("正在加载整个歌单…（1/{0}）"), estPages));
                    for (var start = 2; start <= estPages;)
                    {
                        var end = Math.Min(estPages, start + 5);
                        var tasks = new List<Task<JsonElement>>();
                        for (var p = start; p <= end; p++)
                            tasks.Add(FetchQqPageAsync(p, requestNum));
                        var results = await Task.WhenAll(tasks);
                        var batchAny = false;
                        for (var i = 0; i < results.Length; i++)
                        {
                            foreach (var s in QqApiClient.ParseSongs(results[i]))
                            {
                                if (seen.Add(s.Mid))
                                {
                                    all.Add(s);
                                    batchAny = true;
                                }
                            }
                        }
                        SetStatus(string.Format(Lang.F("正在加载整个歌单…（{0}/{1}）"), end, estPages));
                        start = end + 1;
                        if (!batchAny) break;
                    }

                    // 兜底：若中途每页条数波动仍未满 total，继续顺序补页直到无新增
                    var extraPage = estPages + 1;
                    while (all.Count < total && extraPage <= 100)
                    {
                        var data = await FetchQqPageAsync(extraPage, requestNum);
                        var batch = QqApiClient.ParseSongs(data);
                        if (batch.Count == 0) break;
                        var added = 0;
                        foreach (var s in batch)
                        {
                            if (seen.Add(s.Mid))
                            {
                                all.Add(s);
                                added++;
                            }
                        }
                        if (added == 0) break;
                        extraPage++;
                    }
                }
            }
            catch (Exception ex)
            {
                SetStatus(Lang.T("加载整个歌单失败：") + ex.Message);
            }
            // 专辑按官方 (index_cd, index_album) 排序
            if (qqTab == "album")
                SortAlbumSongs(all);
            return all;
        }

        private async Task<JsonElement> FetchQqPageAsync(int page, int num)
        {
            switch (qqTab)
            {
                case "fav":
                    return await qqApi.GetFavSongsAsync(page, num);
                case "playlists" when currentPlaylistId > 0:
                    return await qqApi.GetSonglistDetailAsync(currentPlaylistId, page, num);
                case "album" when currentAlbumMid.Length > 0:
                    return await qqApi.GetAlbumSongsAsync(currentAlbumMid, page, num);
                default:
                    return await qqApi.SearchAsync(QqSearchBox.Text.Trim(), page, num);
            }
        }

        private void Shuffle<T>(IList<T> list)
        {
            for (var i = list.Count - 1; i > 0; i--)
            {
                var j = shuffleRng.Next(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }

        private static int GetQqTotal(JsonElement data)
        {
            foreach (var key in new[] { "total", "total_num", "total_song_num", "estimate_sum" })
            {
                if (data.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number)
                    return v.GetInt32();
            }
            return 0;
        }

        private void UpdateQqListCount(JsonElement data)
        {
            qqListTotal = GetQqTotal(data);
            QqListCountText.Text = qqListTotal > 0 ? $"共 {qqListTotal} 首" : "";
        }

        /// <summary>当前流媒体列表的排序方式（ComboBoxItem 的 Tag），没有选中时按接口顺序处理。</summary>
        private string CurrentQqSortKey() =>
            QqSortCombo?.SelectedItem is ComboBoxItem item && item.Tag is string key ? key : "default";

        /// <summary>
        /// 按排序键重排列表。显示列表和播放队列共用这一套规则，两边顺序才会一致；
        /// 用 OrderBy 而不是 List.Sort，因为 OrderBy 是稳定排序，同键项的相对顺序不会变。
        /// </summary>
        private static void ApplyQqSort(IList<QqSongItem> list, string key)
        {
            IEnumerable<QqSongItem> sorted = key switch
            {
                "title" => list.OrderBy(s => s.Title, StringComparer.CurrentCultureIgnoreCase),
                "singer" => list.OrderBy(s => s.Singer, StringComparer.CurrentCultureIgnoreCase),
                "duration" => list.OrderBy(s => ParseDuration(s.Duration)),
                "album" => list.OrderBy(s => s.Album, StringComparer.CurrentCultureIgnoreCase),
                _ => list
            };
            var ordered = sorted.ToList();
            list.Clear();
            foreach (var s in ordered) list.Add(s);
        }

        private void QqSort_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (!loaded) return;
            RebuildVisibleQqSongs();
        }

        private static double ParseDuration(string d)
        {
            if (TimeSpan.TryParse("00:" + d, out var ts))
                return ts.TotalSeconds;
            return 0;
        }
        private void QueueSelectMode_Changed(object sender, RoutedEventArgs e)
        {
            queueSelectMode = QueueSelectModeBtn.IsChecked == true;
            QueueList.SelectionMode = queueSelectMode ? SelectionMode.Extended : SelectionMode.Single;
        }

        /// <summary>播放列表行点击：非选择模式播放该曲，选择模式切换选中。</summary>
        private void QueueTrack_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not QueueTrack track) return;
            if (queueSelectMode)
            {
                var item = FindAncestor<ListBoxItem>(btn);
                if (item != null) item.IsSelected = !item.IsSelected;
                return;
            }
            var idx = queueTracks.IndexOf(track);
            if (idx >= 0 && idx != currentQueueIndex)
            {
                currentQueueIndex = idx;
                _ = PlayCurrentQueueAsync();
            }
        }

        /// <summary>播放列表行内下载进度条（复用 QqRowButtonStyle 内置 DlTrack/DlFill）。</summary>
        private void ShowQueueRowProgress(QueueTrack track, double percent)
        {
            var (t, scale) = GetQueueRowProgressElements(track);
            if (t == null || scale == null)
            {
                // 虚拟化/布局中容器可能未生成，下载刚开始时延迟重试一次
                if (percent <= 0) _ = RetryShowQueueProgressAsync(track, percent);
                return;
            }
            EnsureTrackClip(t);
            t.Visibility = Visibility.Visible;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty,
                new DoubleAnimation(percent, TimeSpan.FromMilliseconds(120)));
        }

        private async Task RetryShowQueueProgressAsync(QueueTrack track, double percent)
        {
            await Task.Delay(250);
            var (t, scale) = GetQueueRowProgressElements(track);
            if (t == null || scale == null) return;
            EnsureTrackClip(t);
            t.Visibility = Visibility.Visible;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty,
                new DoubleAnimation(percent, TimeSpan.FromMilliseconds(120)));
        }

        private void HideQueueRowProgress(QueueTrack track)
        {
            var (t, _) = GetQueueRowProgressElements(track);
            if (t != null) t.Visibility = Visibility.Collapsed;
        }

        private async Task HideQueueRowProgressDelayedAsync(QueueTrack track, int delayMs)
        {
            await Task.Delay(delayMs);
            HideQueueRowProgress(track);
        }

        private (Grid? Track, ScaleTransform? Scale) GetQueueRowProgressElements(QueueTrack track)
        {
            var container = QueueList.ItemContainerGenerator.ContainerFromItem(track);
            if (container is not ListBoxItem item)
                return (null, null);
            var t = FindVisualChildByName(item, "DlTrack") as Grid;
            var fill = FindVisualChildByName(item, "DlFill") as Border;
            return (t, fill?.RenderTransform as ScaleTransform);
        }

        private void LangRadio_Changed(object sender, RoutedEventArgs e)
        {
            if (!loaded) return;
            if (LangZh.IsChecked == true) settings.Language = 1;
            else if (LangEn.IsChecked == true) settings.Language = 2;
            else settings.Language = 0;
            SaveSettings();
            if (Application.Current is App app)
                Lang.Apply(Lang.Resolve(settings), app); // replace language dictionary, DynamicResource texts refresh immediately
            UpdateRemoteStatusText();
            RefreshLangBoundTexts();
        }

        /// <summary>语言切换后刷新由代码写入、且当前立即可推导的文本（其余随下一次状态更新/重绘生效）。</summary>
        private void RefreshLangBoundTexts()
        {
            try
            {
                QueueEmptyHint.Text = queueTracks.Count == 0 ? Lang.T("（空）") : Lang.F("共 {0} 首", queueTracks.Count);
            }
            catch { }
        }

        private void UpdateIntervalCombo_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            if (!loaded) return;
            settings.UpdateCheckInterval = Math.Clamp(UpdateIntervalCombo.SelectedIndex, 0, 4);
            SaveSettings();
        }

        private void UpdateCheckNow_Click(object sender, RoutedEventArgs e)
        {
            _ = CheckForUpdatesAsync(manual: true);
        }

        /// <summary>On startup decide whether an automatic check is due (only evaluated at startup).</summary>
        private void CheckForUpdatesOnStart()
        {
            var interval = Math.Clamp(settings.UpdateCheckInterval, 0, 4);
            if (interval == 4) return; // never
            var span = interval switch
            {
                0 => TimeSpan.FromDays(7),
                1 => TimeSpan.FromDays(30),
                2 => TimeSpan.FromDays(92),
                _ => TimeSpan.FromDays(365),
            };
            if (DateTime.TryParse(settings.LastUpdateCheck, CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var last)
                && DateTime.UtcNow - last < span)
            {
                return;
            }
            _ = CheckForUpdatesAsync(manual: false);
        }

        /// <summary>Check GitHub latest release; errors are silent unless the user clicked manually.</summary>
        private async System.Threading.Tasks.Task CheckForUpdatesAsync(bool manual)
        {
            try
            {
                using var client = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(10) };
                client.DefaultRequestHeaders.UserAgent.ParseAdd("AuralDesk/" + CurrentVersion);
                var json = await client.GetStringAsync("https://api.github.com/repos/HowenXu/AuralDesk/releases/latest");
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                var tag = doc.RootElement.TryGetProperty("tag_name", out var tEl) ? tEl.GetString() : null;
                if (string.IsNullOrWhiteSpace(tag) || !Version.TryParse(tag.TrimStart('v'), out var remote)) return;
                // 仅请求成功才记录检查时间：连不上(网络失败)时不记录，下次启动会再检查
                settings.LastUpdateCheck = DateTime.UtcNow.ToString("o");
                SaveSettings();
                if (remote > CurrentVersion)
                {
                    var ask = MessageBox.Show(
                        Lang.T("updateNewTitle") + " v" + remote + "\n\n" + Lang.T("updateOpenRelease") + "?",
                        "AuralDesk", MessageBoxButton.YesNo, MessageBoxImage.Information);
                    if (ask == MessageBoxResult.Yes)
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                            "https://github.com/HowenXu/AuralDesk/releases/latest") { UseShellExecute = true });
                }
                else if (manual)
                {
                    MessageBox.Show(Lang.T("updateUpToDate"), "AuralDesk",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch
            {
                if (manual)
                    MessageBox.Show(Lang.T("updateCheckFailed"), "AuralDesk",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private static Version CurrentVersion =>
            System.Reflection.Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 1, 0);

        private void PreCache_Changed(object sender, TextChangedEventArgs e)
        {
            if (!loaded) return;
            if (int.TryParse(PreCacheBox.Text.Trim(), out var n))
            {
                settings.PrecacheCount = Math.Clamp(n, 1, 8);
                PreCacheBox.Text = settings.PrecacheCount.ToString();
                SaveSettings();
            }
        }

        private void CachePath_Changed(object sender, TextChangedEventArgs e)
        {
            if (loaded) SaveSettings();
        }


        private void LyricOffset_Changed(object sender, TextChangedEventArgs e)
        {
            if (loaded) SaveSettings();
        }
        private void CachePathBrowse_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var dlg = new Microsoft.Win32.OpenFolderDialog
                {
                    Title = "选择缓存目录",
                    InitialDirectory = string.IsNullOrWhiteSpace(CachePathBox.Text)
                        ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
                        : CachePathBox.Text
                };
                if (dlg.ShowDialog() == true)
                {
                    CachePathBox.Text = dlg.FolderName;
                    SaveSettings();
                    SetStatus(Lang.T("缓存目录已更新：") + dlg.FolderName);
                }
            }
            catch (Exception ex)
            {
                LogQqDebug("选择缓存目录失败: " + ex.Message);
            }
        }

        private static T? FindAncestor<T>(DependencyObject? d) where T : DependencyObject
        {
            while (d != null)
            {
                if (d is T match) return match;
                d = System.Windows.Media.VisualTreeHelper.GetParent(d);
            }
            return null;
        }

        // ------------------------------------------------------------------
        // QQ 歌曲行内下载进度条
        // ------------------------------------------------------------------

        private void ShowQqRowProgress(QqSongItem song, double percent)
        {
            if (qqDownloadingSong != null && !ReferenceEquals(qqDownloadingSong, song))
                HideQqRowProgress();
            qqDownloadingSong = song;
            var (track, scale) = GetQqRowProgressElements(song);
            if (track == null || scale == null)
                return;
            EnsureTrackClip(track);
            track.Visibility = Visibility.Visible;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty,
                new DoubleAnimation(percent, TimeSpan.FromMilliseconds(120)));
        }

        /// <summary>把进度条容器裁剪成与卡片一致的圆角形状（贴外缘后按外圆角 10 裁剪）。</summary>
        private static void EnsureTrackClip(Grid track)
        {
            const double radius = 10;
            if (track.Clip is RectangleGeometry existing && Math.Abs(existing.RadiusX - radius) < 0.01)
                return;
            track.Clip = new RectangleGeometry(
                new Rect(0, 0, track.ActualWidth, track.ActualHeight), radius, radius);
            track.SizeChanged += (_, _) =>
            {
                track.Clip = new RectangleGeometry(
                    new Rect(0, 0, track.ActualWidth, track.ActualHeight), radius, radius);
            };
        }

        private void UpdateQqRowProgress(QqSongItem song, double percent)
        {
            if (!ReferenceEquals(qqDownloadingSong, song))
                return;
            var (_, scale) = GetQqRowProgressElements(song);
            if (scale == null)
                return;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty,
                new DoubleAnimation(percent, TimeSpan.FromMilliseconds(150))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
        }

        private void HideQqRowProgress()
        {
            if (qqDownloadingSong == null)
                return;
            var song = qqDownloadingSong;
            qqDownloadingSong = null;
            var (track, _) = GetQqRowProgressElements(song);
            if (track == null)
                return;
            // 加载完成直接消失，不做淡出
            track.Visibility = Visibility.Collapsed;
        }

        /// <summary>延迟隐藏进度条；期间若已切到别的歌则不隐藏。</summary>
        private async Task DelayHideQqRowProgressAsync(int delayMs, QqSongItem song)
        {
            await Task.Delay(delayMs);
            if (ReferenceEquals(qqDownloadingSong, song))
                HideQqRowProgress();
        }

        private (Grid? Track, ScaleTransform? Scale) GetQqRowProgressElements(QqSongItem song)
        {
            // 同一首歌可能在多个列表出现（主歌曲列表 / 搜索单曲 / 歌手歌曲），
            // 下载进度条在所有出现的位置都要显示。
            foreach (var list in new[] { QqSongList, QqSingerSongList, QqSearchSongList })
            {
                var container = list.ItemContainerGenerator.ContainerFromItem(song);
                if (container is not ContentPresenter presenter)
                    continue;
                var track = FindVisualChildByName(presenter, "DlTrack") as Grid;
                var fill = FindVisualChildByName(presenter, "DlFill") as Border;
                if (track != null || fill != null)
                    return (track, fill?.RenderTransform as ScaleTransform);
            }
            return (null, null);
        }

        private static FrameworkElement? FindVisualChildByName(DependencyObject parent, string name)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is FrameworkElement match && match.Name == name)
                    return match;
                var found = FindVisualChildByName(child, name);
                if (found != null)
                    return found;
            }
            return null;
        }

        // ------------------------------------------------------------------
        // QQ 歌词与封面
        // ------------------------------------------------------------------

        private void ClearQqCover()
        {
            try
            {
                CoverImage.Source = null;
                CoverImage.Visibility = Visibility.Collapsed;
                OverlayCoverImage.Source = null;
                OverlayCoverImage.Visibility = Visibility.Collapsed;
            }
            catch
            {
                // 忽略
            }
        }

        private readonly Dictionary<string, BitmapImage> coverCache = new();

        private async Task<BitmapImage?> GetCoverAsync(string albumMid)
        {
            if (coverCache.TryGetValue(albumMid, out var cached))
                return cached;
            var cover = await qqApi.DownloadCoverAsync(albumMid);
            if (cover == null || cover.Length == 0)
            {
                // 网络波动时延迟重试一次
                await Task.Delay(2000);
                cover = await qqApi.DownloadCoverAsync(albumMid);
            }
            if (cover == null || cover.Length == 0)
                return null;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = new MemoryStream(cover);
            bmp.EndInit();
            bmp.Freeze();
            coverCache[albumMid] = bmp;
            return bmp;
        }

        private async Task LoadQqSongMetaAsync(QqSongItem song)
        {
            try
            {
                var albumMid = song.AlbumMid;
                if (string.IsNullOrEmpty(albumMid))
                {
                    // 列表缺专辑信息时补查一次（仍有少数歌曲无专辑数据，保持占位）
                    albumMid = await qqApi.GetAlbumMidAsync(song.Mid) ?? "";
                }
                if (!string.IsNullOrEmpty(albumMid))
                {
                    var bmp = await GetCoverAsync(albumMid);
                    if (bmp != null)
                    {
                        _ = Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
                        {
                            try
                            {
                                CoverImage.Source = bmp;
                                CoverImage.Visibility = Visibility.Visible;
                                CoverImage.Clip = new RectangleGeometry(new Rect(0, 0, 44, 44), 8, 8);
                                OverlayCoverImage.Source = bmp;
                                OverlayCoverImage.Visibility = Visibility.Visible;
                                OverlayCoverImage.Clip = new RectangleGeometry(new Rect(0, 0, 300, 300), 20, 20);
                            }
                            catch { }
                        }));
                    }
                }

                var lrc = await qqApi.GetLyricAsync(song.Mid);
                var merged = lrc != null ? MergeLyrics(lrc.Value.Lyric, lrc.Value.Trans) : null;
                _ = Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
                {
                    try
                    {
                        if (merged != null && merged.Count > 0)
                        {
                            BuildLyricEntries(merged);
                            ResetPlayback();
                        }
                        else
                        {
                            ShowNoLyrics();
                        }
                    }
                    catch { }
                }));
            }
            catch (Exception ex)
            {
                LogQqDebug("歌词/封面加载失败: " + ex.Message);
                _ = Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
                {
                    try { ShowNoLyrics(); } catch { }
                }));
            }
        }

        // ------------------------------------------------------------------
        // 歌词：初始化 / 高亮 / 淡入淡出
        // ------------------------------------------------------------------

        private void InitLyrics()
        {
            if (lyricFadeReady) return;
            lyricFadeReady = true;
            ShowNoLyrics();
            LyricScroller.SizeChanged += (s, e) => UpdateLyricSpacers();
            playTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            playTimer.Tick += PlayTick;
            playTimer.Start();
        }


        private void SetActiveLyric(int index, bool animate)
        {
            if (index < 0 || index >= lyricLines.Count) return;
            var accent = (SolidColorBrush)FindResource("AccentBrush");
            var primary = (SolidColorBrush)FindResource("TextPrimaryBrush");
            if (activeLyricIndex >= 0 && activeLyricIndex != index &&
                activeLyricIndex < lyricLines.Count)
            {
                var prevMain = lyricLines[activeLyricIndex];
                prevMain.FontWeight = FontWeights.Normal;
                FadeLyric(prevMain, lyricOriginalColors[activeLyricIndex], 0.72, animate);
                AnimateFontSize(prevMain, MainFont, animate);
                if (activeLyricIndex < lyricTrans.Count)
                {
                    var prevTrans = lyricTrans[activeLyricIndex];
                    prevTrans.FontWeight = FontWeights.Normal;
                    FadeLyric(prevTrans, lyricTransOriginalColors[activeLyricIndex], 0.55, animate);
                    AnimateFontSize(prevTrans, TransFont, animate);
                }
            }
            activeLyricIndex = index;
            var curMain = lyricLines[index];
            curMain.FontWeight = FontWeights.SemiBold;
            FadeLyric(curMain, accent.Color, 1.0, animate);
            AnimateFontSize(curMain, MainFontActive, animate);
            if (index < lyricTrans.Count)
            {
                var curTrans = lyricTrans[index];
                curTrans.FontWeight = FontWeights.SemiBold;
                FadeLyric(curTrans, primary.Color, 0.95, animate);
                AnimateFontSize(curTrans, TransFontActive, animate);
            }
            ScrollLyricToCenter(curMain);
        }

        private void ScrollLyricToCenter(TextBlock main)
        {
            if (LyricScroller == null || main.Parent is not FrameworkElement entry) return;
            if (LyricScroller.ViewportHeight <= 0) return;
            var p = entry.TranslatePoint(new Point(0, 0), LyricScroller);
            // 当前句垂直中心放在视口 38% 处（中间偏上，更符合视觉）
            double target = p.Y + LyricScroller.VerticalOffset + entry.ActualHeight / 2 -
                            LyricScroller.ViewportHeight * 0.38;
            AnimateScrollTo(Math.Max(0, target));
        }

        private void AnimateScrollTo(double target)
        {
            if (LyricScroller == null) return;
            double start = LyricScroller.VerticalOffset;
            scrollStart = start;
            scrollDelta = target - start;
            if (Math.Abs(scrollDelta) < 0.5)
            {
                scrollAnimating = false;
                CompositionTarget.Rendering -= ScrollRenderTick;
                return;
            }
            scrollStartTime = DateTime.UtcNow;
            if (!scrollAnimating)
            {
                scrollAnimating = true;
                CompositionTarget.Rendering += ScrollRenderTick;
            }
        }

        private void ScrollRenderTick(object? sender, EventArgs e)
        {
            double t = (DateTime.UtcNow - scrollStartTime).TotalMilliseconds / 450.0;
            if (t >= 1)
            {
                t = 1;
                scrollAnimating = false;
                CompositionTarget.Rendering -= ScrollRenderTick;
            }
            // easeInOutCubic：起步与收尾都平缓
            double eased = t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
            LyricScroller.ScrollToVerticalOffset(scrollStart + scrollDelta * eased);
        }


        /// <summary>解析 LRC 文本为（时间, 歌词）列表，无有效行返回 null。</summary>
        private static List<(TimeSpan time, string text)>? ParseLrcText(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;
            var parsed = new List<(TimeSpan time, string text)>();
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim().Trim('\r');
                var m = Regex.Match(line, @"^\[(\d{1,2}):(\d{2})(?:[.:](\d{1,3}))?\](.*)$");
                if (!m.Success) continue;
                var min = int.Parse(m.Groups[1].Value);
                var sec = int.Parse(m.Groups[2].Value);
                var frac = m.Groups[3].Success ? int.Parse(m.Groups[3].Value.PadRight(3, '0')) / 1000.0 : 0.0;
                var lyricText = m.Groups[4].Value.Trim();
                if (lyricText.Length == 0) continue;
                parsed.Add((TimeSpan.FromMinutes(min) + TimeSpan.FromSeconds(sec + frac), lyricText));
            }
            return parsed.Count > 0 ? parsed : null;
        }

        /// <summary>合并原文与翻译歌词：每条目 =（时间, 原文, 翻译）。</summary>
        private static List<(TimeSpan time, string main, string trans)>? MergeLyrics(string lyric, string trans)
        {
            var main = ParseLrcText(lyric);
            if (main == null) return null;
            var transParsed = ParseLrcText(trans);
            var transMap = new Dictionary<TimeSpan, string>();
            if (transParsed != null)
            {
                foreach (var (t, s) in transParsed)
                    if (!transMap.ContainsKey(t))
                        transMap[t] = s;
            }
            var entries = new List<(TimeSpan time, string main, string trans)>();
            foreach (var (t, s) in main)
            {
                entries.Add((t, s, transMap.TryGetValue(t, out var tr) ? tr : ""));
            }
            return entries;
        }

        private void BuildLyricEntries(List<(TimeSpan time, string main, string trans)> entries)
        {
            LyricList.Children.Clear();
            // 防御性清空并行列表（正常流程先 ShowNoLyrics，这里兜底避免换歌时残留旧索引）
            lyricLines.Clear();
            lyricTrans.Clear();
            lyricTimes.Clear();
            lyricOriginalColors.Clear();
            lyricTransOriginalColors.Clear();
            activeLyricIndex = -1;
            lyricEntries.Clear();
            lyricEntries.AddRange(entries);
            var secondary = (SolidColorBrush)FindResource("TextSecondaryBrush");
            var dim = (SolidColorBrush)FindResource("TextDimBrush");
            // 上下留白：让第一句也能滚到正常播放位置，最后一句同理
            topSpacer = new Border { Height = 0, IsHitTestVisible = false };
            bottomSpacer = new Border { Height = 0, IsHitTestVisible = false };
            LyricList.Children.Add(topSpacer);
            for (int i = 0; i < entries.Count; i++)
            {
                var mainText = entries[i].main;
                var transText = entries[i].trans;
                var entry = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
                var mainTb = new TextBlock
                {
                    Text = mainText,
                    FontSize = 15,
                    Foreground = new SolidColorBrush(secondary.Color),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Opacity = 0.72,
                    Cursor = Cursors.Hand
                };
                var transTb = new TextBlock
                {
                    Text = transText,
                    FontSize = 12.5,
                    Foreground = new SolidColorBrush(dim.Color),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(0, 2, 0, 0),
                    Opacity = 0.55,
                    Cursor = Cursors.Hand
                };
                if (string.IsNullOrEmpty(transText))
                    transTb.Visibility = Visibility.Collapsed;
                entry.Children.Add(mainTb);
                entry.Children.Add(transTb);
                lyricLines.Add(mainTb);
                lyricTrans.Add(transTb);
                lyricTimes.Add(entries[i].time);
                lyricOriginalColors.Add(secondary.Color);
                lyricTransOriginalColors.Add(dim.Color);
                LyricList.Children.Add(entry);
            }
            LyricList.Children.Add(bottomSpacer);
        }


        private void UpdateLyricSpacers()
        {
            if (LyricScroller == null || topSpacer == null || bottomSpacer == null) return;
            double vp = LyricScroller.ViewportHeight;
            if (vp <= 0) return;
            topSpacer.Height = vp * 0.38;
            bottomSpacer.Height = vp * 0.62;
        }
        private void PlayTick(object? sender, EventArgs e)
        {
            // QQ 播放上报（听歌记录/最近播放）与输出方式无关
            TickPlayReport();
            // HQPlayer 不是当前输出时，左下角链路卡片仍要反映它的真实状态：2 秒刷一次
            if (!UseHqOutput && hqOn && (DateTime.UtcNow - lastHqChainPoll).TotalSeconds >= 2)
            {
                lastHqChainPoll = DateTime.UtcNow;
                _ = RefreshHqChainAsync();
            }
            if (UseHqOutput)
            {
                _ = HqPollAsync();
                return;
            }
            if (UseFoobarOutput)
            {
                _ = FbPollAsync();
                return;
            }
            // 真实音频文件播放：进度完全由播放器驱动，不走演示时钟
            if (systemPlayer.HasFile)
            {
                UpdateProgressUi();
                SyncActiveLyric(systemPlayer.Position);
                // 兜底：个别格式（如部分 m4a/ogg）播完不触发 PlaybackStopped 事件，
                // 用位置到达文件末尾来补一次自然切歌（lastPlayStart 时间窗防误跳）。
                if (systemPlayer.IsPlaying && systemPlayer.Length.TotalSeconds > 1 &&
                    systemPlayer.Position >= systemPlayer.Length - TimeSpan.FromMilliseconds(500))
                {
                    if ((DateTime.UtcNow - lastPlayStart).TotalMilliseconds >= 500)
                    {
                        isPlaying = false;
                        SyncPlayIcon();
                        _ = PlayNextQueueAsync(completed: true, automatic: true);
                        return;
                    }
                }
                // 定期保存进度（每 5 秒一次，避免频繁写盘）
                if (settings.ResumeMode >= 2 && systemPlayer.IsPlaying)
                {
                    var now = DateTime.UtcNow;
                    if ((now - lastResumeSave).TotalSeconds >= 5)
                    {
                        lastResumeSave = now;
                        settings.LastSongPosition = systemPlayer.Position.TotalSeconds;
                        SaveSettings();
                    }
                }
                return;
            }
            if (!isPlaying) return;
            playbackPos += TimeSpan.FromMilliseconds(100);
            if (totalDurationSeconds > 0 && playbackPos.TotalSeconds >= totalDurationSeconds)
            {
                UpdateProgressUi();
                StopPlayback();
                return;
            }
            UpdateProgressUi();
            int next = activeLyricIndex + 1;
            if (next < lyricTimes.Count && playbackPos >= lyricTimes[next])
            {
                SetActiveLyric(next, true);
            }
        }

        /// <summary>
        /// foobar2000 输出：轮询 beefweb 的播放状态，驱动进度/歌词并检测自然播完。
        /// 与 HQPlayer 一样要看门狗，避免「交给播放器后一直不起播」把队列卡死。
        /// </summary>
        private async Task FbPollAsync()
        {
            if (fbPolling) return;
            var throttleMs = (fbIsPlaying || fbPrevState == "playing") ? 250 : 2000;
            if (fbPrevState.Length > 0 && (DateTime.UtcNow - lastFbPoll).TotalMilliseconds < throttleMs) return;
            fbPolling = true;
            try
            {
                lastFbPoll = DateTime.UtcNow;
                var status = await Task.Run(() => foobar.GetStatus());
                if (status == null)
                {
                    fbFailCount++;
                    if (fbFailCount >= 2)
                    {
                        var wasPlaying = fbIsPlaying;
                        fbIsPlaying = false;
                        fbHadPlayed = false;
                        FbClockSetRunning(false);
                        fbStatus = null;
                        foobarActiveOutput = "";
                        UpdateChainCard();
                        // 通知只在「本来在播」时提示；停止/暂停时关闭 foobar 也要把卡片置为未连接
                        if (wasPlaying)
                        {
                            SyncPlayIcon();
                            SetStatus(Lang.T("Foobar2000 连接已断开"));
                        }
                    }
                    return;
                }
                fbFailCount = 0;
                var prevState = fbPrevState;
                fbPrevState = status.State;
                fbStatus = status;
                // foobar 的输出设备 2 秒刷新一次（链路卡片用）
                if ((DateTime.UtcNow - lastFoobarOutputPoll).TotalSeconds > 2)
                {
                    lastFoobarOutputPoll = DateTime.UtcNow;
                    var outDesc = await Task.Run(() => foobar.GetActiveOutputDescription());
                    if (!string.IsNullOrEmpty(outDesc)) foobarActiveOutput = outDesc;
                }
                UpdateChainCard();
                if (status.Duration > 1) fbLastDuration = status.Duration;
                if (status.IsPlaying) fbLastPos = status.Position;
                FbClockSetRunning(status.IsPlaying);
                if (status.IsPlaying) FbClockResync(status.Position);
                // 进度与歌词由本方法驱动（HQPlayer 那条是同理由 HqPollAsync 自己驱动的）
                if (status.IsPlaying || status.IsPaused)
                {
                    UpdateProgressUi();
                    SyncActiveLyric(TimeSpan.FromSeconds(FbElapsedSeconds()));
                }
                if (fbIsPlaying != status.IsPlaying)
                {
                    fbIsPlaying = status.IsPlaying;
                    SyncPlayIcon();
                }
                // 起播看门狗：交给 foobar 后长时间不进入播放态（文件损坏/输出设备被占用）
                if (fbPlayRequestTime != DateTime.MinValue && !status.IsPlaying &&
                    (DateTime.UtcNow - fbPlayRequestTime).TotalSeconds > 25)
                {
                    fbPlayRequestTime = DateTime.MinValue;
                    LogQqDebug("foobar2000 长时间未开始播放，强制切下一首");
                    _ = PlayNextQueueAsync(automatic: true);
                    return;
                }
                if (status.IsPlaying)
                {
                    fbPlayRequestTime = DateTime.MinValue;
                    fbHadPlayed = true;
                    return;
                }
                // 自然播完：必须是「确实播放过」之后状态变成 stopped，或暂停但已走到文件末尾。
                // 绝不能把「用户按暂停」当成播完，否则一暂停就跳下一首、队列一路抢跑。
                var ended = false;
                if (fbHadPlayed)
                {
                    if (status.State == "stopped")
                    {
                        // 播完后 position/duration 归零，用播放期间的残留值判断是否真的走到结尾；
                        // 用户在 foobar 里手动按停止（位置还在中段）时不自动跳曲，跟随播放器停在原处。
                        var nearEnd = fbLastDuration > 1 && fbLastPos >= fbLastDuration - 2.0;
                        // 时长未知时不要猜「播完了」：猜错的代价是用户一按停止就整队往前跑
                        ended = nearEnd;
                        // 只在状态刚变成 stopped 的那一次记日志，避免轮询刷屏
                        if (prevState != "stopped")
                            LogQqDebug(string.Format(
                                "foobar2000 停止：lastPos={0:F1} lastDur={1:F1} → {2}",
                                fbLastPos, fbLastDuration, ended ? "播完切歌" : "手动停止，保持当前曲"));
                    }
                    else if (status.IsPaused && status.Duration > 1 &&
                             status.Position >= status.Duration - 0.5) ended = true;
                }
                if (ended && fbPlayRequestTime == DateTime.MinValue)
                {
                    fbHadPlayed = false;
                    fbStatus = null;
                    _ = PlayNextQueueAsync(completed: true, automatic: true);
                }
            }
            finally
            {
                fbPolling = false;
            }
        }

        /// <summary>Foobar2000 播放/暂停切换。</summary>
        private async Task FbPlayToggleAsync()
        {
            var ok = await Task.Run(() => foobar.PlayPause());
            if (ok)
            {
                lastFbPoll = DateTime.MinValue;
                var status = await Task.Run(() => foobar.GetStatus());
                if (status != null)
                {
                    fbStatus = status;
                    fbIsPlaying = status.IsPlaying;
                    SyncPlayIcon();
                }
            }
            else if (currentQueueIndex >= 0 && currentQueueIndex < queueTracks.Count)
            {
                _ = PlayCurrentQueueAsync();
            }
        }

        /// <summary>
        /// 把本地文件交给 Foobar2000 播放（beefweb HTTP API）。
        /// 返回 false 时已完成提示，调用方按需决定是否跳过当前曲。
        /// </summary>
        private async Task<bool> PlayViaFoobarAsync(string file)
        {
            var result = await Task.Run(() => foobar.PlayFile(file));
            if (result != FoobarPlayResult.Ok)
            {
                SetStatus(result == FoobarPlayResult.RestartRequired
                    ? Lang.T("已把缓存目录加入 beefweb 白名单，请重启 Foobar2000 后重试")
                    : Lang.T("Foobar2000 播放失败：请确认 Foobar2000 已启动并安装 beefweb 插件"));
                LogQqDebug("Foobar2000 播放失败: " + file);
                return false;
            }
            fbIsPlaying = true;
            fbHadPlayed = false;
            fbPrevState = "";
            fbLastPos = 0;
            fbLastDuration = 0;
            FbClockReset();
            lastFbPoll = DateTime.MinValue;
            fbPlayRequestTime = DateTime.UtcNow;
            return true;
        }

        /// <summary>foobar2000 的自计时播放位置：播放期间本地累加，暂停或停止时冻结在原处。</summary>
        private double FbElapsedSeconds()
        {
            var t = fbClockBase;
            if (fbClockRunning) t += DateTime.UtcNow - fbClockStart;
            return Math.Max(0, t.TotalSeconds);
        }

        private void FbClockSetRunning(bool running)
        {
            if (running == fbClockRunning) return;
            if (running)
            {
                fbClockStart = DateTime.UtcNow;
                fbClockRunning = true;
            }
            else
            {
                fbClockBase += DateTime.UtcNow - fbClockStart;
                fbClockRunning = false;
            }
        }

        /// <summary>
        /// 用播放器回报的位置校准自计时。本地时钟是按下播放后才开始累加的，
        /// 会带上「轮询延迟 + 输出缓冲」的固定滞后，这里按差值补回来；
        /// 差值很小时不动，避免每次轮询都把进度条拽一下。
        /// </summary>
        private void FbClockResync(double remotePosition)
        {
            if (!fbClockRunning || remotePosition <= 0) return;
            var drift = remotePosition - FbElapsedSeconds();
            if (Math.Abs(drift) < 0.4) return;
            fbClockBase = TimeSpan.FromSeconds(remotePosition);
            fbClockStart = DateTime.UtcNow;
        }

        private void FbClockReset()
        {
            fbClockBase = TimeSpan.Zero;
            fbClockStart = DateTime.MinValue;
            fbClockRunning = false;
        }

        /// <summary>HQPlayer 输出：轮询控制协议，驱动进度/歌词并检测自然播完。</summary>
        private async Task HqPollAsync()
        {
            if (hqPolling) return;
            var throttleMs = (isPlaying || hqIsPlaying || hqPrevState == 2) ? 250 : 2000;
            if (hqPrevState != -1 && (DateTime.UtcNow - lastHqPoll).TotalMilliseconds < throttleMs) return;
            hqPolling = true;
            try
            {
                lastHqPoll = DateTime.UtcNow;
                var status = await Task.Run(() =>
                {
                    var s = hqPlayer.GetStatus();
                    if (s == null) return s;
                    // 处理链（配置值）+ 四张枚举表：卡片要显示名字而不是索引。
                    // 列表只在模式变化时失效，平时走 60s 缓存。
                    var st = hqPlayer.GetState();
                    if (st != null && st.Mode != hqChainModeSeen)
                    {
                        hqPlayer.InvalidateLists();
                        hqChainModeSeen = st.Mode;
                    }
                    hqChainState = st;
                    hqFilters = hqPlayer.GetList("filters");
                    hqShapers = hqPlayer.GetList("shapers");
                    // 采样率列表能直接反映输出设备在不在线，刷新要快（2 秒）
                    var refreshRates = (DateTime.UtcNow - lastHqRatesPoll).TotalSeconds > 2;
                    if (refreshRates) lastHqRatesPoll = DateTime.UtcNow;
                    hqRates = hqPlayer.GetList("rates", refreshRates);
                    hqModes = hqPlayer.GetList("modes");
                    return s;
                });
                if (status == null)
                {
                    hqFailCount++;
                    if (hqFailCount >= 2)
                    {
                        SetHqConnected(false);
                        hqLastStatus = null;
                        hqChainState = null;
                        UpdateChainCard();
                        hqPrevState = -1;
                        hqAwaitStart = false;
                        hqPlayRequestTime = DateTime.MinValue;
                        if (hqIsPlaying)
                        {
                            hqIsPlaying = false;
                            SyncPlayIcon();
                            SetStatus(Lang.T("HQPlayer 连接已断开"));
                        }
                    }
                    return;
                }
                hqFailCount = 0;
                hqLastStatus = status;
                SetHqConnected(true, status.ActiveRate, status.ActiveMode, status.Track, status.TracksTotal);
                UpdateChainCard();
                hqVolume = status.Volume;
                if (!hqVolumeEditing && HqVolumeBox != null)
                    HqVolumeBox.Text = hqVolume.ToString("0.#", CultureInfo.InvariantCulture);
                var oldHqPlaying = hqIsPlaying;
                var prevHqState = hqPrevState;
                hqPrevState = status.State;
                hqIsPlaying = status.State == 2;
                // 刚交给 HQPlayer 时可能还会读到上一首的尾巴（位置接近末尾）。
                // 位置不可能比「发出播放命令后经过的时间」跑得还快，用这一点区分新旧曲。
                if (status.State == 2 && hqPlayingSince == DateTime.MinValue)
                {
                    var sinceRequest = hqPlayRequestTime == DateTime.MinValue
                        ? double.MaxValue
                        : (DateTime.UtcNow - hqPlayRequestTime).TotalSeconds;
                    if (status.Position < 5.0 ||
                        (sinceRequest < 30 && status.Position <= sinceRequest + 15))
                    {
                        hqPlayingSince = DateTime.UtcNow;
                        hqPlayedThisTrack = true;
                    }
                }
                // 只在播放中记录有效位置/时长；HQPlayer 停止后会把这两个值清零
                if (status.State == 2)
                {
                    if (status.Position > 0) hqLastPlayPos = status.Position;
                    if (status.Length > 1) hqLastPlayLen = status.Length;
                }
                // 用户可能在 HQPlayer 里手动暂停/停止，这里把真实状态同步到播放键
                if (oldHqPlaying != hqIsPlaying)
                    SyncPlayIcon();
                // HQPlayer 里直接播本地文件（本软件队列为空）：把曲名同步到「正在播放」面板
                if (status.State == 2 && queueTracks.Count == 0 &&
                    !string.IsNullOrEmpty(status.Song) && status.Song != hqExternalSong)
                {
                    hqExternalSong = status.Song;
                    UpdateNowPlayingInfo(status.Song, "", Lang.T("HQPlayer"));
                }
                else if (status.State != 2)
                {
                    hqExternalSong = "";
                }
                // 播放请求后长时间未进入播放状态（HQPlayer 加载卡住）→ 切下一首
                // 只在「已经交给 HQPlayer、正在等它起播」时才计时：切歌后通常还要下载几十秒，
                // 那段时间 HQPlayer 是停止态，用时间戳判断会误杀，导致队列一路抢跑到实际播放之前
                if (hqAwaitStart &&
                    hqPlayRequestTime != DateTime.MinValue &&
                    !hqPlayedThisTrack &&
                    (DateTime.UtcNow - hqPlayRequestTime).TotalSeconds > 25)
                {
                    LogQqDebug("HQPlayer 长时间未开始播放，强制切下一首");
                    hqAwaitStart = false;
                    hqPlayRequestTime = DateTime.MinValue;
                    lastHqPosition = -1;
                    lastHqMoveTime = DateTime.MinValue;
                    try { hqPlayer.Stop(); } catch { }
                    await PlayNextQueueAsync(automatic: true);
                    return;
                }
                if (hqPlayedThisTrack && hqPlayRequestTime != DateTime.MinValue)
                {
                    hqAwaitStart = false;
                    hqPlayRequestTime = DateTime.MinValue;
                }
                // 播放中位置长时间不前进（解码卡死）→ 强制切下一首
                if (status.State == 2)
                {
                    // 位置还压在开头（HQPlayer 仍在预缓冲）不算卡死，避免刚起播就被切走
                    if (status.Position > 3.0 && lastHqPosition >= 0 &&
                        Math.Abs(status.Position - lastHqPosition) < 0.5)
                    {
                        if (lastHqMoveTime == DateTime.MinValue)
                            lastHqMoveTime = DateTime.UtcNow;
                        else if ((DateTime.UtcNow - lastHqMoveTime).TotalSeconds > 12)
                        {
                            LogQqDebug("HQPlayer 播放卡住（位置长时间未前进），强制切下一首");
                            lastHqPosition = -1;
                            lastHqMoveTime = DateTime.MinValue;
                            try { hqPlayer.Stop(); } catch { }
                            await PlayNextQueueAsync(automatic: true);
                            return;
                        }
                    }
                    else
                    {
                        lastHqPosition = status.Position;
                        lastHqMoveTime = DateTime.MinValue;
                    }
                }
                else
                {
                    lastHqPosition = -1;
                    lastHqMoveTime = DateTime.MinValue;
                }
                if (status.Length > 0) totalDurationSeconds = status.Length;
                playbackPos = TimeSpan.FromSeconds(status.Position);
                UpdateProgressUi();
                SyncActiveLyric(playbackPos);
                if (settings.ResumeMode >= 2 && status.State == 2)
                {
                    var now = DateTime.UtcNow;
                    if ((now - lastResumeSave).TotalSeconds >= 5)
                    {
                        lastResumeSave = now;
                        settings.LastSongPosition = status.Position;
                        SaveSettings();
                    }
                }
                // 自然播完：播放中位置到达文件末尾，或刚停止且最后位置接近末尾。
                // 关键点：只在「停止后位置被清零」时才用残留值；播放中的 position=0
                // 是正常的起播缓冲，绝不能拿它去套上一首的末尾位置，否则每首都会被秒切。
                var knownLen = status.Length > 1
                    ? status.Length
                    : (status.State == 0 ? hqLastPlayLen : 0);
                var knownPos = status.Position > 0
                    ? status.Position
                    : (status.State == 0 ? hqLastPlayPos : 0);
                var trackAge = hqPlayingSince == DateTime.MinValue
                    ? 0
                    : (DateTime.UtcNow - hqPlayingSince).TotalSeconds;
                // 再给曲目一个最短观察时间：除极短音效外，没有任何一首歌会在 2 秒内
                // 合法播完；这条能挡住解码器/升频刚启动时的状态抖动。
                var minPlaySeconds = knownLen > 1 ? Math.Min(2.0, knownLen / 2.0) : 2.0;
                var finishedNaturally =
                    currentQueueIndex >= 0 && currentQueueIndex < queueTracks.Count &&
                    hqPlayedThisTrack && knownLen > 1 && knownPos > 1.0 &&
                    trackAge >= minPlaySeconds &&
                    ((status.State == 2 && knownPos >= knownLen - 0.8) ||
                     ((status.State == 0 || status.State == 3) &&
                      knownPos >= knownLen - 3.0));
                if (finishedNaturally)
                {
                    LogQqDebug($"HQPlayer 播完：state={status.State} " +
                               $"pos={knownPos:F1}/{knownLen:F1} trackAge={trackAge:F1}s");
                    hqPrevState = -1;
                    hqIsPlaying = false;
                    SyncPlayIcon();
                    await PlayNextQueueAsync(completed: true, automatic: true);
                }
                else if (hqPlayedThisTrack && status.State == 0 && prevHqState != 0)
                {
                    // 用户手动停止：保持停止，不自动接下一首
                    hqIsPlaying = false;
                    SyncPlayIcon();
                    SetStatus(Lang.T("HQPlayer 已停止"));
                }
            }
            finally
            {
                hqPolling = false;
            }
        }

        private void ResetPlayback()
        {
            playbackPos = TimeSpan.Zero;
            activeLyricIndex = -1;
            SetActiveLyric(0, false);
            UpdateProgressUi();
        }

        private void StopPlayback()
        {
            lastPlayStart = DateTime.UtcNow;
            isPlaying = false;
            PlayBtn.Content = "\uE768";
            OverlayPlayBtn.Content = "\uE768";
            ResetPlayback();
        }

        private void UpdateProgressUi()
        {
            double pos, total;
            if (UseFoobarOutput)
            {
                // foobar2000 只回报离散状态，位置由本地自计时提供；时长优先用文件真实时长
                pos = FbElapsedSeconds();
                total = fbStatus != null && fbStatus.Duration > 1 ? fbStatus.Duration : totalDurationSeconds;
            }
            else if (!UseHqOutput && systemPlayer.HasFile && systemPlayer.Length.TotalSeconds > 0)
            {
                pos = systemPlayer.Position.TotalSeconds;
                total = systemPlayer.Length.TotalSeconds;
            }
            else
            {
                pos = playbackPos.TotalSeconds;
                total = totalDurationSeconds;
            }
            BottomPosText.Text = FormatTime(pos);
            BottomDurText.Text = FormatTime(total);
            OverlayPosText.Text = FormatTime(pos);
            OverlayDurText.Text = FormatTime(total);
            double frac = total > 0 ? Math.Min(1.0, pos / total) : 0;
            if (BottomProgressTrack.ActualWidth > 0)
            {
                BottomProgressFill.Width = BottomProgressTrack.ActualWidth * frac;
            }
            if (OverlayProgressTrack.ActualWidth > 0)
            {
                OverlayProgressFill.Width = OverlayProgressTrack.ActualWidth * frac;
            }
        }

        /// <summary>按播放位置推进/回退歌词高亮。</summary>
        private void SyncActiveLyric(TimeSpan pos)
        {
            if (lyricTimes.Count == 0)
                return;
            var seconds = pos.TotalSeconds - settings.LyricOffsetMs / 1000.0; // 歌词偏移（正=延后）
            // 一次跨过多行（切歌、时钟校准、拖动后）要直接定位到最后一句已开始的歌词，
            // 逐个 tick 只前进一行会滞后好几秒
            var target = activeLyricIndex;
            while (target + 1 < lyricTimes.Count && seconds >= lyricTimes[target + 1].TotalSeconds)
                target++;
            if (target > activeLyricIndex)
            {
                SetActiveLyric(target, true);
                return;
            }
            if (activeLyricIndex >= 0 && seconds < lyricTimes[activeLyricIndex].TotalSeconds)
            {
                var idx = 0;
                while (idx < lyricTimes.Count - 1 && lyricTimes[idx + 1].TotalSeconds <= seconds)
                    idx++;
                SetActiveLyric(idx, true);
            }
        }


        private static string FormatTime(double seconds)
        {
            var ts = TimeSpan.FromSeconds(Math.Max(0, seconds));
            return $"{(int)ts.TotalMinutes}:{ts.Seconds:D2}";
        }

        private void AnimateFontSize(TextBlock tb, double to, bool animate)
        {
            if (!animate || !tb.IsVisible)
            {
                tb.FontSize = to;
                return;
            }
            tb.BeginAnimation(
                TextBlock.FontSizeProperty,
                new DoubleAnimation(to, TimeSpan.FromMilliseconds(300))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
                });
        }
        private void FadeLyric(TextBlock tb, Color toColor, double toOpacity, bool animate)
        {
            if (!animate || !tb.IsVisible)
            {
                ((SolidColorBrush)tb.Foreground).Color = toColor;
                tb.Opacity = toOpacity;
                return;
            }
            var dur = TimeSpan.FromMilliseconds(300);
            ((SolidColorBrush)tb.Foreground).BeginAnimation(
                SolidColorBrush.ColorProperty,
                new ColorAnimation(toColor, dur) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } });
            tb.BeginAnimation(
                UIElement.OpacityProperty,
                new DoubleAnimation(toOpacity, dur) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } });
        }

        /// <summary>更新「返回当前播放歌曲」按钮可见性（当前项脱离可视区时出现）。</summary>
        private void UpdateJumpButtons()
        {
            UpdateQueueJumpButton();
            UpdateGlobalJumpButton();
        }

        private void UpdateQueueJumpButton()
        {
            if (QueueJumpCurrentBtn == null) return;
            // 仅队列视图下显示
            if (QueuePanel.Visibility != Visibility.Visible)
            {
                SetJumpButtonVisible(QueueJumpCurrentBtn, false);
                return;
            }
            var cur = currentQueueIndex >= 0 && currentQueueIndex < queueTracks.Count
                ? queueTracks[currentQueueIndex] : null;
            bool show = false;
            if (cur != null && QueueList.ActualHeight > 0)
            {
                var container = QueueList.ItemContainerGenerator.ContainerFromItem(cur);
                if (container is not FrameworkElement fe)
                {
                    // 虚拟化容器未生成：用户看不到即显示按钮
                    show = true;
                }
                else
                {
                    var pos = fe.TranslatePoint(new Point(0, 0), QueueList);
                    show = pos.Y < -fe.ActualHeight || pos.Y > QueueList.ActualHeight;
                }
            }
            SetJumpButtonVisible(QueueJumpCurrentBtn, show);
        }

        /// <summary>全局「返回当前播放歌曲」按钮：QQ 歌曲列表/队列之外的所有视图（首页、歌单列表、设置等）可用。</summary>
        private void UpdateGlobalJumpButton()
        {
            if (GlobalJumpBtn == null) return;
            var hasCurrent = currentQueueIndex >= 0 && currentQueueIndex < queueTracks.Count;
            // 队列视图用 QueueJumpCurrentBtn；歌曲列表/其他视图不显示返回按钮
            var inQqSongList = QqPanel.Visibility == Visibility.Visible
                && QqSongScroller.Visibility == Visibility.Visible;
            var inQueue = QueuePanel.Visibility == Visibility.Visible;
            SetJumpButtonVisible(GlobalJumpBtn, hasCurrent && !inQqSongList && !inQueue);
        }

        private QqSongItem? GetCurrentQqSongItem()
        {
            if (currentQueueIndex < 0 || currentQueueIndex >= queueTracks.Count) return null;
            var cur = queueTracks[currentQueueIndex];
            if (cur.QqSong != null) return cur.QqSong;
            return qqSongs.FirstOrDefault(s => s.Mid == cur.QqMid);
        }

        /// <summary>平滑显示/隐藏跳转按钮（显示时取消进行中的淡出，避免"滚动几次后消失"）。</summary>
        private void SetJumpButtonVisible(Button btn, bool show)
        {
            if (btn == null) return;
            if (show)
            {
                // 立即取消淡出动画，确保按钮一定回来
                btn.BeginAnimation(UIElement.OpacityProperty, null);
                if (btn.Visibility != Visibility.Visible)
                    btn.Visibility = Visibility.Visible;
                if (btn.Opacity < 0.99)
                {
                    btn.BeginAnimation(UIElement.OpacityProperty,
                        new DoubleAnimation(btn.Opacity, 1, TimeSpan.FromMilliseconds(200))
                        { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                }
                else
                {
                    btn.Opacity = 1;
                }
            }
            else if (btn.Visibility == Visibility.Visible)
            {
                var anim = new DoubleAnimation(btn.Opacity, 0, TimeSpan.FromMilliseconds(200))
                    { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
                anim.Completed += (_, _) =>
                {
                    if (btn.Visibility == Visibility.Visible && btn.Opacity <= 0.01)
                        btn.Visibility = Visibility.Collapsed;
                };
                btn.BeginAnimation(UIElement.OpacityProperty, anim);
            }
        }

        /// <summary>全局按钮：切到包含当前歌曲的视图并滚动到该歌曲。</summary>
        private void GlobalJumpCurrent_Click(object sender, RoutedEventArgs e)
        {
            var cur = GetCurrentQqSongItem();
            var inList = cur != null && qqSongs.Any(s => s.Mid == cur.Mid);
            if (inList && IsQqSource())
            {
                // 切到 QQ 音乐视图并显示歌曲列表
                ShowView("stream");
                QqHomeScroller.Visibility = Visibility.Collapsed;
                QqPlaylistScroller.Visibility = Visibility.Collapsed;
                QqSongScroller.Visibility = Visibility.Visible;
                QqHomeBtn.Visibility = Visibility.Visible;
                ScrollQqListToSong(cur!);
            }
            else if (currentQueueIndex >= 0 && currentQueueIndex < queueTracks.Count)
            {
                ShowView("queue");
                QueueList.ScrollIntoView(queueTracks[currentQueueIndex]);
            }
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(UpdateJumpButtons));
        }

        /// <summary>滚动 QQ 歌曲列表到指定歌曲（容器未生成时按索引估算）。</summary>
        private void ScrollQqListToSong(QqSongItem cur)
        {
            var container = QqSongList.ItemContainerGenerator.ContainerFromItem(cur);
            if (container is FrameworkElement fe)
            {
                fe.BringIntoView();
            }
            else
            {
                var idx = qqSongs.IndexOf(cur);
                if (idx >= 0)
                    QqSongScroller.ScrollToVerticalOffset(Math.Max(0, idx * 62.0 - 100));
            }
        }

        private void QueueJumpCurrent_Click(object sender, RoutedEventArgs e)
        {
            if (currentQueueIndex >= 0 && currentQueueIndex < queueTracks.Count)
            {
                QueueList.ScrollIntoView(queueTracks[currentQueueIndex]);
                _ = Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(UpdateQueueJumpButton));
            }
        }

        private void QueueScroll_Changed(object sender, ScrollChangedEventArgs e)
        {
            UpdateQueueJumpButton();
        }
    }
}
