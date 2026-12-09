using System;
using System.Threading.Tasks;
using Windows.Media.Control;
class ProbeLiveMusic
{
    [STAThread] static int Main()
    {
        var probe = Read();
        try
        {
            if (!probe.Wait(4000)) { Console.WriteLine("SMTC timed out."); return 0; }
            return probe.Result;
        }
        catch (Exception error) { Console.WriteLine("SMTC unavailable: " + error.GetBaseException().Message); return 0; }
    }
    private static async Task<int> Read()
    {
        var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        var sessions = manager.GetSessions();
        Console.WriteLine("SMTC sessions: " + sessions.Count);
        foreach (var item in sessions)
        {
            var media = await item.TryGetMediaPropertiesAsync();
            var timeline = item.GetTimelineProperties();
            var status = item.GetPlaybackInfo();
            Console.WriteLine("Status=" + (status == null ? "unknown" : status.PlaybackStatus.ToString()) +
                " | title=" + media.Title + " | artist=" + media.Artist +
                " | seconds=" + (timeline == null ? 0 : (timeline.EndTime - timeline.StartTime).TotalSeconds));
        }
        return 0;
    }
}

