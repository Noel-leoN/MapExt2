using System;
using System.IO;
using Colossal.IO.AssetDatabase;
using Colossal.UI.Binding;
using Game;
using Game.Audio;
using Game.Audio.Radio;
using Game.SceneFlow;
using Game.UI;
using SimpleRadio.Settings;

namespace SimpleRadio.Core
{
    /// <summary>
    /// SimpleRadio 歌单前端数据绑定系统（事件驱动，零每帧开销）。
    ///
    /// 绑定组 <c>simpleRadio</c>：
    /// - <c>songs</c>：当前本 Mod 电台的固定展示歌单（换台与热刷新时推送）
    /// - <c>nowPlaying</c>：当前播放曲目在 <c>songs</c> 中的下标（无匹配或紧急广播时为 -1）
    /// - <c>playMode</c>：全局 <see cref="PlaybackOrder"/> 枚举整数值（与设置页双向联动）
    /// - <c>playSong(int)</c>：点播指定下标曲目
    /// - <c>setPlayMode(int)</c>：切换全局播放顺序并持久化到 .coc
    /// </summary>
    public partial class SimpleRadioUISystem : UISystemBase
    {
        // === Constants ===
        private const string kGroup = "simpleRadio";

        /// <summary>
        /// 推送至前端的单曲只读数据模型。
        /// </summary>
        public readonly struct SongItem : IJsonWritable
        {
            public readonly string Title;
            public readonly string Artist;
            public readonly int DurationMs;

            public SongItem(string title, string artist, int durationMs)
            {
                Title = title ?? string.Empty;
                Artist = artist ?? string.Empty;
                DurationMs = durationMs;
            }

            public void Write(IJsonWriter writer)
            {
                writer.TypeBegin("simpleRadio.SongItem");
                writer.PropertyName("title");
                writer.Write(Title ?? string.Empty);
                writer.PropertyName("artist");
                writer.Write(Artist ?? string.Empty);
                writer.PropertyName("durationMs");
                writer.Write(DurationMs);
                writer.TypeEnd();
            }
        }

        // === Singleton ===
        internal static SimpleRadioUISystem Instance { get; private set; }

        // === Fields ===
        private Radio _radio;
        private AudioAsset[] _currentSongs = Array.Empty<AudioAsset>();
        private ValueBinding<SongItem[]> _songsBinding;
        private ValueBinding<int> _nowPlayingBinding;
        private ValueBinding<int> _playModeBinding;

        // === Lifecycle ===

        public override GameMode gameMode => GameMode.Game;

        protected override void OnCreate()
        {
            base.OnCreate();
            Instance = this;
            Enabled = (GameManager.instance.gameMode & gameMode) != 0;

            PlaybackOrder initialMode = Mod.Instance?.Settings?.PlaybackOrder ?? PlaybackOrder.Shuffle;

            AddBinding(_songsBinding = new ValueBinding<SongItem[]>(
                kGroup,
                "songs",
                Array.Empty<SongItem>(),
                new ArrayWriter<SongItem>(new ValueWriter<SongItem>())));

            AddBinding(_nowPlayingBinding = new ValueBinding<int>(kGroup, "nowPlaying", -1));
            AddBinding(_playModeBinding = new ValueBinding<int>(kGroup, "playMode", (int)initialMode));
            AddBinding(new TriggerBinding<int>(kGroup, "playSong", OnPlaySong));
            AddBinding(new TriggerBinding<int>(kGroup, "setPlayMode", OnSetPlayMode));

            // 严禁读取 StationLoader.RadioInstance（主菜单阶段恒为 null），改为从 AudioManager 取实例
            AttachRadio(AudioManager.instance?.radio);
            if (_radio != null)
            {
                RefreshChannelState(_radio);
            }
        }

        protected override void OnDestroy()
        {
            DetachRadio();
            if (ReferenceEquals(Instance, this))
            {
                Instance = null;
            }
            base.OnDestroy();
        }

        // === 外部通知 ===

        /// <summary>
        /// 由 <see cref="Patches.RadioChannelPatch"/> 在切台完成后调用。
        /// </summary>
        internal void NotifyChannelChanged(Radio radio)
        {
            AttachRadio(radio);
            RefreshChannelState(radio);
        }

        /// <summary>
        /// 由 <see cref="SimpleRadioSettings.PlaybackOrder"/> setter 调用，反向同步前端表头状态。
        /// </summary>
        internal void NotifyPlayModeChanged(PlaybackOrder mode)
        {
            _playModeBinding?.Update((int)mode);
        }

        // === 事件回调 ===

        private void OnRadioReloaded(Radio radio)
        {
            // 原版 Radio.Reloaded?.Invoke 无 try/catch，此处兜底避免异常打断后续订阅者或上抛到 OnGameLoaded
            try
            {
                RefreshChannelState(radio);
            }
            catch (Exception e)
            {
                Mod.Logger.Warn(e, "刷新歌单界面状态失败。");
            }
        }

        private void OnClipChanged(Radio radio, AudioAsset asset)
        {
            try
            {
                UpdateNowPlaying(asset);
            }
            catch (Exception e)
            {
                Mod.Logger.Warn(e, "更新当前播放曲目高亮失败。");
            }
        }

        private void OnPlaySong(int songIndex)
        {
            Radio radio = _radio ?? AudioManager.instance?.radio;
            if (radio == null) return;

            AttachRadio(radio);
            PlaybackControl.PlayClip(radio, songIndex);
        }

        private void OnSetPlayMode(int rawMode)
        {
            if (!Enum.IsDefined(typeof(PlaybackOrder), rawMode)) return;

            var mode = (PlaybackOrder)rawMode;
            SimpleRadioSettings settings = Mod.Instance?.Settings;
            if (settings == null) return;

            if (settings.PlaybackOrder != mode)
            {
                // setter 会同步触发 PlaylistOrder.OnModeChanged() 与 NotifyPlayModeChanged()
                settings.PlaybackOrder = mode;
                settings.ApplyAndSave();
            }

            _playModeBinding?.Update((int)settings.PlaybackOrder);
        }

        // === 辅助方法 ===

        private void AttachRadio(Radio radio)
        {
            if (radio == null || ReferenceEquals(_radio, radio)) return;

            DetachRadio();
            _radio = radio;
            _radio.Reloaded += OnRadioReloaded;
            _radio.ClipChanged += OnClipChanged;
        }

        private void DetachRadio()
        {
            if (_radio == null) return;

            _radio.Reloaded -= OnRadioReloaded;
            _radio.ClipChanged -= OnClipChanged;
            _radio = null;
        }

        private void RefreshChannelState(Radio radio)
        {
            AudioAsset[] songs = radio?.currentChannel != null
                ? PlaylistOrder.GetSongs(radio.currentChannel)
                : Array.Empty<AudioAsset>();

            _currentSongs = songs;

            if (songs.Length == 0)
            {
                _songsBinding?.Update(Array.Empty<SongItem>());
                _nowPlayingBinding?.Update(-1);
                return;
            }

            var items = new SongItem[songs.Length];
            for (int i = 0; i < songs.Length; i++)
            {
                items[i] = BuildSongItem(songs[i]);
            }

            _songsBinding?.Update(items);
            UpdateNowPlaying(radio?.currentClip.m_Asset);
        }

        private void UpdateNowPlaying(AudioAsset asset)
        {
            if (asset == null || _currentSongs.Length == 0)
            {
                _nowPlayingBinding?.Update(-1);
                return;
            }

            int index = Array.IndexOf(_currentSongs, asset);
            _nowPlayingBinding?.Update(index);
        }

        private static SongItem BuildSongItem(AudioAsset asset)
        {
            if (asset == null)
            {
                return new SongItem(string.Empty, string.Empty, 0);
            }

            // 原版 AudioAsset.GetMetaTag 未对 m_Metatags 判空，先检查公开 metaTags 避免空引用
            bool hasMetaTags = asset.metaTags != null;
            string title = hasMetaTags ? asset.GetMetaTag(AudioAsset.Metatag.Title) : null;
            if (string.IsNullOrEmpty(title))
            {
                try
                {
                    title = Path.GetFileNameWithoutExtension(asset.path ?? string.Empty);
                }
                catch (ArgumentException)
                {
                    title = asset.name ?? string.Empty;
                }
            }

            string artist = (hasMetaTags ? asset.GetMetaTag(AudioAsset.Metatag.Artist) : null) ?? string.Empty;

            double rawDuration = asset.durationMs;
            int durationMs = (!double.IsNaN(rawDuration) && !double.IsInfinity(rawDuration) && rawDuration > 0.0)
                ? (int)Math.Min(int.MaxValue, Math.Round(rawDuration))
                : 0;

            return new SongItem(title ?? string.Empty, artist, durationMs);
        }
    }
}
