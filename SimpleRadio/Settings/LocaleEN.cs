using Colossal;
using System.Collections.Generic;

namespace SimpleRadio.Settings
{
    public class LocaleEN : IDictionarySource
    {
        private readonly SimpleRadioSettings m_Setting;

        public LocaleEN(SimpleRadioSettings setting)
        {
            m_Setting = setting;
        }

        public IEnumerable<KeyValuePair<string, string>> ReadEntries(
            IList<IDictionaryEntryError> errors,
            Dictionary<string, int> indexCounts)
        {
            return new Dictionary<string, string>
            {
                // === Mod 名称 ===
                { m_Setting.GetSettingsLocaleID(), "SimpleRadio" },

                // === Tab ===
                { m_Setting.GetOptionTabLocaleID(SimpleRadioSettings.kTabInfo), "Info" },
                { m_Setting.GetOptionTabLocaleID(SimpleRadioSettings.kTabFormat), "Format" },

                // === Group: Status ===
                { m_Setting.GetOptionGroupLocaleID(SimpleRadioSettings.kGroupStatus), "Status" },

                { m_Setting.GetOptionLabelLocaleID(nameof(SimpleRadioSettings.StationInfo)), "Loaded Stations" },
                { m_Setting.GetOptionDescLocaleID(nameof(SimpleRadioSettings.StationInfo)),
                    "Number of custom stations loaded from the data folder." },

                { m_Setting.GetOptionLabelLocaleID(nameof(SimpleRadioSettings.SongInfo)), "Loaded Songs" },
                { m_Setting.GetOptionDescLocaleID(nameof(SimpleRadioSettings.SongInfo)),
                    "Total number of audio files loaded across all stations." },

                { m_Setting.GetOptionLabelLocaleID(nameof(SimpleRadioSettings.IgnoredInfo)), "Ignored Audio Files" },
                { m_Setting.GetOptionDescLocaleID(nameof(SimpleRadioSettings.IgnoredInfo)),
                    "Number of audio files skipped during scanning (unsupported audio formats, disabled formats, or audio files placed inside subfolders). Check SimpleRadio.log for details." },

                { m_Setting.GetOptionLabelLocaleID(nameof(SimpleRadioSettings.DataPath)), "Data Folder" },
                { m_Setting.GetOptionDescLocaleID(nameof(SimpleRadioSettings.DataPath)),
                    "Path to the SimpleRadio data folder. Each subfolder here is a station; put its audio files (.ogg, .mp3, .wav) directly inside, as folders within a station are not scanned." },

                // === Group: Actions ===
                { m_Setting.GetOptionGroupLocaleID(SimpleRadioSettings.kGroupActions), "Actions" },

                { m_Setting.GetOptionLabelLocaleID(nameof(SimpleRadioSettings.OpenDataFolder)), "Open Data Folder" },
                { m_Setting.GetOptionDescLocaleID(nameof(SimpleRadioSettings.OpenDataFolder)),
                    "Open the SimpleRadio data folder in Windows Explorer.\n\n" +
                    "To add a custom station:\n" +
                    "1. Create a subfolder (folder name = station name)\n" +
                    "2. Place audio files directly inside it (.ogg, .mp3, .wav); folders within it are not scanned\n" +
                    "3. Optionally add an icon.svg, or an .m3u8 playlist to set the Sequential play order\n" +
                    "4. Click 'Refresh Stations' or restart the game" },

                { m_Setting.GetOptionLabelLocaleID(nameof(SimpleRadioSettings.RefreshStations)), "♫ Refresh Stations" },
                { m_Setting.GetOptionDescLocaleID(nameof(SimpleRadioSettings.RefreshStations)),
                    "Re-scan the data folder and reload all custom stations without restarting the game.\n\n" +
                    "Use this after adding or removing audio files, or editing a playlist." },

                // === 播放設定 ===
                { m_Setting.GetOptionGroupLocaleID(SimpleRadioSettings.kGroupPlayback), "Playback" },
                { m_Setting.GetOptionLabelLocaleID(nameof(SimpleRadioSettings.RestoreLastStation)), "Restore Last Used Station" },
                { m_Setting.GetOptionDescLocaleID(nameof(SimpleRadioSettings.RestoreLastStation)),
                    "Resume the last station used across cities. When disabled, each city uses the station in its save. " +
                    "Applies the next time you enter a city." },

                { m_Setting.GetOptionLabelLocaleID(nameof(SimpleRadioSettings.PlaylistTip)),
                    "Tip: In Sequential mode, put an .m3u8 playlist in a station folder to set your own play order, then click 'Refresh Stations'." },

                { m_Setting.GetOptionLabelLocaleID(nameof(SimpleRadioSettings.PlaybackOrder)), "Playback Order" },
                { m_Setting.GetOptionDescLocaleID(nameof(SimpleRadioSettings.PlaybackOrder)),
                    "How songs on custom stations are ordered.\n\n" +
                    "Shuffle: each song plays once per round in random order, and a new round doesn't open with the songs that ended the last one.\n\n" +
                    "Sequential: songs play in file name order (as sorted in Windows Explorer) and loop. " +
                    "If the station folder has an .m3u or .m3u8 playlist (saved as UTF-8), its order comes first and files it doesn't list follow by file name. " +
                    "Click 'Refresh Stations' after editing the playlist.\n\n" +
                    "When you switch, the current song and the one already queued finish first, then the new order begins." },
                { m_Setting.GetEnumValueLocaleID(PlaybackOrder.Shuffle), "Shuffle" },
                { m_Setting.GetEnumValueLocaleID(PlaybackOrder.Sequential), "Sequential" },

                // === Group: Formats ===
                { m_Setting.GetOptionGroupLocaleID(SimpleRadioSettings.kGroupFormats), "Audio Formats" },

                { m_Setting.GetOptionLabelLocaleID(nameof(SimpleRadioSettings.EnableMP3)), "Enable MP3 Support" },
                { m_Setting.GetOptionDescLocaleID(nameof(SimpleRadioSettings.EnableMP3)),
                    "Allow loading .mp3 audio files.\n\n" +
                    "MP3 is widely supported and works reliably. Click 'Refresh Stations' to apply." },

                { m_Setting.GetOptionLabelLocaleID(nameof(SimpleRadioSettings.EnableWAV)), "Enable WAV Support" },
                { m_Setting.GetOptionDescLocaleID(nameof(SimpleRadioSettings.EnableWAV)),
                    "Allow loading .wav audio files.\n\n" +
                    "WARNING: WAV files are uncompressed and typically 10x larger than OGG/MP3 " +
                    "(~30-50 MB per song). This may significantly increase disk usage " +
                    "and cause brief stuttering on HDD when switching tracks.\n\n" +
                    "Recommended: Convert WAV to OGG or MP3 for better performance.\n\n" +
                    "Click 'Refresh Stations' to apply." },

                // === In-game Playlist UI ===
                { "SimpleRadio.UI.PlaylistTitle", "Playlist" },
                { "SimpleRadio.UI.SongCount", "{0} tracks" },
                { "SimpleRadio.UI.ModeShuffle", "Shuffle" },
                { "SimpleRadio.UI.ModeSequential", "Sequential" },
                { "SimpleRadio.UI.ModeTooltip", "Switch global playback order (synced with mod settings)" },
                { "SimpleRadio.UI.LocateCurrent", "Locate current track" },
                { "SimpleRadio.UI.EmptyPlaylist", "No tracks in this station" },
                { "SimpleRadio.UI.PageInfo", "Page {0} / {1}" },
                { "SimpleRadio.UI.PrevPage", "Prev" },
                { "SimpleRadio.UI.NextPage", "Next" },
                { "SimpleRadio.UI.FallbackButtonTooltip", "SimpleRadio Playlist" },
                { "SimpleRadio.UI.FallbackNotCustomStation", "Select a SimpleRadio custom station in the radio panel to view its playlist." },
                { "SimpleRadio.UI.Close", "Close" },
            };
        }

        public void Unload() { }
    }
}
