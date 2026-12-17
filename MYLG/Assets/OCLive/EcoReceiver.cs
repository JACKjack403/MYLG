using System;
using System.Net;
using System.Net.Sockets;

namespace OCLive
{
    // Unity and the offline smoke test share the same receiver and filter.
    public sealed class EcoReceiver : IDisposable
    {
        readonly byte[] packet = new byte[256];
        readonly float[] target = new float[7];
        public readonly float[] Smooth = new float[7];
        // funnel, pucker, stretch, close, inner, outer L/R, down L/R, squint, wide, lean X/Z
        readonly float[] extra = new float[13];
        public readonly float[] Studio = new float[13];
        public int Frames { get; private set; }
        public int Port { get; private set; }
        public float FaceAge { get; private set; }
        public bool Tracking { get { return FaceAge < .35f && Frames > 0; } }
        public float GazeX { get; private set; }
        public float GazeY { get; private set; }
        float eyeX, eyeY;
        bool eyesClosed;
        readonly bool feedback;
        readonly byte[] receipt = { 79, 67, 49 }; // OC1
        EndPoint sender = new IPEndPoint(IPAddress.Loopback,0);
        float nextReceipt;
        float lastFace = -10;
        Socket socket;

        public EcoReceiver(int port = 39540) : this(port,false) { }

        public EcoReceiver(int port, bool feedback)
        {
            this.feedback = feedback;
            socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            try
            {
                socket.Bind(new IPEndPoint(IPAddress.Loopback, port));
                Port = ((IPEndPoint)socket.LocalEndPoint).Port;
                socket.Blocking = false;
            }
            catch { Dispose(); throw; }
        }

        void ReadLatest(float now)
        {
            if (socket == null) return;
            try
            {
                for (int n = 0; n < 4 && socket.Poll(0, SelectMode.SelectRead); n++)
                {
                    int bytes = feedback ? socket.ReceiveFrom(packet,ref sender) : socket.Receive(packet);
                    if (bytes != 28 && bytes != 36 && bytes != 88) continue;
                    bool valid = true;
                    for (int i = 0; i < bytes/4; ++i)
                    {
                        float value = BitConverter.ToSingle(packet, 4 * i);
                        if (float.IsNaN(value) || float.IsInfinity(value)) valid = false;
                    }
                    if (!valid) continue;
                    for (int i = 0; i < 7; ++i)
                    {
                        float value = BitConverter.ToSingle(packet, 4 * i);
                        target[i] = i < 3 ? Math.Max(-25, Math.Min(value, 25)) : Math.Max(0, Math.Min(value, 1));
                    }
                    if (bytes==88)
                    {
                        for (int i=0; i<extra.Length; ++i)
                            extra[i] = Math.Max(i<11 ? 0f : -1f,Math.Min(1f,BitConverter.ToSingle(packet,36+4*i)));
                    }
                    else Array.Clear(extra,0,extra.Length);
                    eyesClosed = Math.Max(target[3],target[4]) > .45f;
                    if (bytes == 28)
                    {
                        eyeX = eyeY = GazeX = GazeY = 0;
                    }
                    else if (!eyesClosed)
                    {
                        eyeX = Math.Max(-1,Math.Min(1,BitConverter.ToSingle(packet,28)));
                        eyeY = Math.Max(-1,Math.Min(1,BitConverter.ToSingle(packet,32)));
                    }
                    lastFace = now;
                    Frames++;
                    if (feedback && now >= nextReceipt)
                    {
                        nextReceipt = now + .1f;
                        try { socket.SendTo(receipt,sender); }
                        catch (SocketException) { /* A closing tracker must not stop the receiver. */ }
                    }
                }
            }
            catch (SocketException e)
            {
                if (e.SocketErrorCode != SocketError.WouldBlock && e.SocketErrorCode != SocketError.MessageSize
                    && !(feedback && e.SocketErrorCode == SocketError.ConnectionReset))
                    throw;
            }
        }

        public void Tick(float now, float deltaTime)
        {
            ReadLatest(now);
            FaceAge = now - lastFace;
            bool tracking = Tracking;
            if (!tracking || !eyesClosed)
            {
                float gain = 1 - (float)Math.Exp(-(tracking ? 18 : 8) * deltaTime);
                GazeX += ((tracking ? eyeX : 0) - GazeX) * gain;
                GazeY += ((tracking ? eyeY : 0) - GazeY) * gain;
            }
            float mouth = 1-(float)Math.Exp(-(tracking ? 29 : 8)*deltaTime);
            float face = 1-(float)Math.Exp(-(tracking ? 17 : 8)*deltaTime);
            for (int i=0;i<Studio.Length;i++)
                Studio[i] += ((tracking ? extra[i] : 0)-Studio[i])*(i<4 ? mouth : face);
            for (int i = 0; i < Smooth.Length; ++i)
            {
                float speed = !tracking ? 8 : i == 3 || i == 4 ? 40 : i == 5 ? 24 : 13;
                Smooth[i] += ((tracking ? target[i] : 0) - Smooth[i]) * (1 - (float)Math.Exp(-speed * deltaTime));
            }
        }

        public void Dispose() { if (socket != null) socket.Dispose(); socket = null; }
    }
}
