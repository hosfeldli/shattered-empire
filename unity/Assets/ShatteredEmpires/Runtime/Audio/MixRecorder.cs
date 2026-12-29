using System;
using System.Collections.Concurrent;
using System.IO;
using UnityEngine;

namespace SE.Runtime.Audio
{
    /// <summary>
    /// fb/music dev capture (inert unless a capture adds it): records the final mix heard at the listener to a 16-bit
    /// stereo WAV. The audio thread hands copies of each buffer to the main thread, which writes them; Stop closes the
    /// file with its header sizes. Used by -music-shots (GameBootstrap.MusicShots.cs).
    /// </summary>
    public sealed class MixRecorder : MonoBehaviour
    {
        readonly ConcurrentQueue<float[]> pending = new ConcurrentQueue<float[]>();
        FileStream file;
        int channels = 2, rate, samples;
        volatile bool recording;

        public void Begin(string path)
        {
            End();
            rate = AudioSettings.outputSampleRate;
            file = new FileStream(path, FileMode.Create, FileAccess.Write);
            file.Write(new byte[44], 0, 44);
            samples = 0;
            recording = true;
        }

        public void End()
        {
            recording = false;
            if (file == null) return;
            Flush();
            WriteHeader();
            file.Dispose(); file = null;
        }

        void OnAudioFilterRead(float[] data, int ch)
        {
            if (!recording) return;
            channels = ch;
            var copy = new float[data.Length];
            Array.Copy(data, copy, data.Length);
            pending.Enqueue(copy);
        }

        /// <summary>Rewrite the header every 2 s (-mix-rec), so a hard-closed player still leaves a readable file.</summary>
        public bool KeepHeader;
        float headerAt;

        void Update()
        {
            if (file == null) return;
            Flush();
            if (KeepHeader && Time.realtimeSinceStartup - headerAt > 2f) { headerAt = Time.realtimeSinceStartup; WriteHeader(); file.Seek(0, SeekOrigin.End); }
        }
        void OnDestroy() => End();

        void Flush()
        {
            while (pending.TryDequeue(out var buf))
            {
                var bytes = new byte[buf.Length * 2];
                for (int i = 0; i < buf.Length; i++)
                {
                    short s = (short)Mathf.Clamp(Mathf.RoundToInt(buf[i] * 32767f), -32768, 32767);
                    bytes[i * 2] = (byte)s; bytes[i * 2 + 1] = (byte)(s >> 8);
                }
                file.Write(bytes, 0, bytes.Length);
                samples += buf.Length;
            }
        }

        void WriteHeader()
        {
            int dataBytes = samples * 2;
            file.Seek(0, SeekOrigin.Begin);
            var w = new BinaryWriter(file);
            w.Write(new[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' }); w.Write(36 + dataBytes);
            w.Write(new[] { (byte)'W', (byte)'A', (byte)'V', (byte)'E' });
            w.Write(new[] { (byte)'f', (byte)'m', (byte)'t', (byte)' ' }); w.Write(16); w.Write((short)1); w.Write((short)channels);
            w.Write(rate); w.Write(rate * channels * 2); w.Write((short)(channels * 2)); w.Write((short)16);
            w.Write(new[] { (byte)'d', (byte)'a', (byte)'t', (byte)'a' }); w.Write(dataBytes);
            w.Flush();
        }
    }
}
