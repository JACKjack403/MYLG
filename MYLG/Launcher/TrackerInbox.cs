using System;
using System.Diagnostics;

namespace OCLive
{
    // One inbox per capture session. The pipe reader keeps draining while WPF is
    // busy or minimized. Only UI reports pass through here, never motion packets.
    sealed class TrackerInbox
    {
        readonly object gate=new object();
        readonly Action wake;
        readonly Stopwatch heartbeat=Stopwatch.StartNew();
        string input, calibration, preview, calKey, meterValues;
        bool minimized, meters, framing, statusChanged, queued;

        public TrackerInbox(Action wakeUi) { wake=wakeUi; }

        public TimeSpan UntilTimeout
        {
            get { lock (gate) return TimeSpan.FromSeconds(6)-heartbeat.Elapsed; }
        }

        public void RequestSnapshot()
        {
            lock (gate)
            {
                heartbeat.Restart();
                calKey=input=meterValues=calibration=preview=null;
                statusChanged=false;
            }
        }

        void Schedule()
        {
            if (minimized || queued || (!statusChanged && calibration==null && preview==null)) return;
            queued=true;
            wake(); // Only posts to the dispatcher. Never wait on the UI thread.
        }

        public void Configure(bool hidden, bool calibrating, bool previewOpen)
        {
            lock (gate)
            {
                minimized=hidden;
                meters=calibrating;
                if (!meters) meterValues=null;
                framing=previewOpen && !hidden;
                if (!framing) preview=null;
                Schedule();
            }
        }

        // With the panel closed only the status, profile, face and receipt
        // fields affect the UI. Ignore changes to the four live meter values.
        static string StatusKey(string line)
        {
            int end=-1;
            for (int i=0;i<5;i++)
            {
                end=line.IndexOf(' ',end+1);
                if (end<0) return line;
            }
            return line.Substring(0,end);
        }

        public void Receive(string line)
        {
            if (line==null) return;
            lock (gate)
            {
                if (line.StartsWith("INPUT ",StringComparison.Ordinal))
                {
                    int split=line.IndexOf(' ',6);
                    if (split<=6 || split!=line.Length-2 || (line[split+1]!='0' && line[split+1]!='1')) return;
                    bool same=input==line && heartbeat.Elapsed.TotalSeconds<6;
                    heartbeat.Restart();
                    if (same) return;
                    input=line;
                    statusChanged=true;
                }
                else if (line.StartsWith("CAL ",StringComparison.Ordinal))
                {
                    string key=StatusKey(line);
                    if (calKey==key && (!meters || meterValues==line)) return;
                    if (calKey!=key) statusChanged=true;
                    calKey=key;
                    if (meters) meterValues=line;
                    calibration=line;
                }
                else if (framing && line.StartsWith("PREVIEW ",StringComparison.Ordinal))
                    preview=line;
                else return;
                Schedule();
            }
        }

        public bool Drain(out string report, out string status, out string frame)
        {
            lock (gate)
            {
                queued=false;
                report=calibration;
                status=statusChanged ? input : null;
                frame=preview;
                if (minimized) return false;
                statusChanged=false;
                calibration=preview=null;
                return report!=null || status!=null || frame!=null;
            }
        }
    }
}
