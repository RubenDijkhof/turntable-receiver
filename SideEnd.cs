using System;
using System.Collections.Generic;
using System.Linq;

// Notices when a record side has ended. The run-out groove is never silent, so this compares the sound with
// the music on the same record, and uses the median of each second so that single pops don't count.
class SideEnd
{
    const int MusicNeeded = 60;     // seconds of music before a side can end
    const int QuietNeeded = 25;     // much longer than the gap between two songs
    const double QuietShare = 0.05; // of the usual music level
    const float MusicLevel = 0.01f;

    readonly List<float> samples = new List<float>();
    readonly Queue<float> music = new Queue<float>();  // level of the last two minutes of music
    double secondStart = -1;
    int musicSeconds, quietSeconds;

    public bool Ended { get; private set; }

    public void Reset()
    {
        samples.Clear(); music.Clear();
        secondStart = -1;
        musicSeconds = quietSeconds = 0;
        Ended = false;
    }

    // Give the current sound level and the time in seconds. True once, at the moment the side has ended.
    public bool Add(float peak, double time)
    {
        if (secondStart < 0) secondStart = time;
        samples.Add(peak);
        if (time - secondStart < 1) return false;
        float level = Median(samples);
        samples.Clear();
        secondStart = time;

        bool quiet = music.Count == 0 ? level < MusicLevel : level < Median(music) * QuietShare;
        if (!quiet)
        {
            quietSeconds = Math.Max(0, quietSeconds - 5);
            music.Enqueue(level);
            if (music.Count > 120) music.Dequeue();
            musicSeconds++;
            if (musicSeconds >= 5) Ended = false;  // the next side is playing
            return false;
        }
        quietSeconds++;
        if (musicSeconds < MusicNeeded || quietSeconds < QuietNeeded) return false;
        musicSeconds = quietSeconds = 0;  // keep the music level, so that loud crackle is not taken for the next side
        Ended = true;
        return true;
    }

    static float Median(IEnumerable<float> values)
    {
        var v = values.OrderBy(x => x).ToList();
        return v[v.Count / 2];
    }
}
