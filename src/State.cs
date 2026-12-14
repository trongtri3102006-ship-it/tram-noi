using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace TramNoi
{
    [DataContract]
    internal sealed class TaskItem
    {
        [DataMember] public string Title { get; set; }
        [DataMember] public DateTime When { get; set; }
        [DataMember] public bool Done { get; set; }
        [DataMember] public bool Reminded { get; set; }
        public override string ToString()
        {
            return (Done ? "✓  " : "○  ") + When.ToString("HH:mm") + "    " + Title;
        }
    }

    [DataContract]
    internal sealed class Settings
    {
        internal const int MinimumOpacityPercent = 85;
        [DataMember] public string ScreenName = "";
        [DataMember] public int Position = 1;
        [DataMember] public bool AlwaysOnTop = true;
        [DataMember] public bool? AutoCollapse;
        [DataMember] public bool ManualDock;
        [DataMember] public bool? AutoLyrics;
        [DataMember] public bool? Glass;
        [DataMember(EmitDefaultValue = false)] public int? OpacityPercent;
        [DataMember] public bool? Spectrum;
        [DataMember] public bool? BrowserTransfers;
        [DataMember] public List<TaskItem> Tasks = new List<TaskItem>();
        [DataMember] public List<string> Files = new List<string>();
        [DataMember] public Dictionary<string, int> Water = new Dictionary<string, int>();
        [DataMember] public int WaterGoal = 2000;
        [DataMember] public double Volume = .8;
        [DataMember] public string City = "";
        [DataMember] public double Latitude;
        [DataMember] public double Longitude;
    }

    internal sealed class SettingsFile
    {
        private readonly string path;
        private static readonly DataContractSerializer serializer =
            new DataContractSerializer(typeof(Settings));

        public SettingsFile(string directory)
        {
            path = Path.Combine(directory, "settings.xml");
        }

        public Settings Read()
        {
            if (!File.Exists(path)) return new Settings();
            using (var stream = File.OpenRead(path))
            {
                var state = (Settings)serializer.ReadObject(stream);
                state.Tasks = state.Tasks ?? new List<TaskItem>();
                state.Files = state.Files ?? new List<string>();
                state.Water = state.Water ?? new Dictionary<string, int>();
                if (state.WaterGoal < 250) state.WaterGoal = 2000;
                if (state.OpacityPercent.HasValue)
                    state.OpacityPercent = Math.Max(Settings.MinimumOpacityPercent, Math.Min(100, state.OpacityPercent.Value));
                state.Position = Placement.Normalize(state.Position);
                return state;
            }
        }

        public void Write(Settings state)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + ".tmp";
            using (var stream = File.Create(temporary))
                serializer.WriteObject(stream, state);
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
        }
    }

    internal static class Placement
    {
        private const double SideHeight = .46;

        public static int Normalize(int position)
        {
            return position >= 0 && position < 9 ? position % 3 : 1;
        }

        public static Point Fit(Rectangle workArea, Size size, Settings state)
        {
            int width = Math.Max(0, workArea.Width - size.Width);
            int anchor = Normalize(state.Position);
            if (anchor == 1) return new Point(workArea.Left + width / 2, workArea.Top);
            int middle = workArea.Top + (int)Math.Round(workArea.Height * SideHeight);
            int top = Math.Max(workArea.Top, Math.Min(middle - size.Height / 2, workArea.Bottom - size.Height));
            return new Point(anchor == 0 ? workArea.Left : workArea.Left + width, top);
        }
    }

    internal static class WindowsStartup
    {
        internal const string Argument = "--startup";
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string Entry = "TramNoi";

        internal static bool IsRegistered()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                return key != null && key.GetValue(Entry) is string;
        }

        internal static string CommandFor(string executable)
        {
            string command = "\"" + executable + "\" " + Argument;
            if (command.Length > 260) throw new IOException("Startup command is too long.");
            return command;
        }

        internal static void SetRegistered(bool enabled)
        {
            if (!enabled)
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey, true))
                    if (key != null) key.DeleteValue(Entry, false);
                return;
            }

            string command = CommandFor(Application.ExecutablePath);
            using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (key == null) throw new IOException("Startup registry key is unavailable.");
                key.SetValue(Entry, command, RegistryValueKind.String);
            }
        }
    }
}

