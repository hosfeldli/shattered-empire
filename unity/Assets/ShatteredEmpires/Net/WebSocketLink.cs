using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SE.Core.Protocol;

namespace SE.Net
{
    /// <summary>
    /// The WebSocket transport. Receiving and JSON decoding never run on the main thread:
    ///  - a background loop reads whole messages into one pooled reassembly buffer (ArrayPool);
    ///  - small messages are decoded inline from that buffer, large ones (full syncs, snapshots) on the thread pool from
    ///    a pooled copy of their bytes (no per-message string);
    ///  - binary frames (capability snap-bin-v1, docs/performance/PROTOCOL.md §2): the stateful unit section is decoded
    ///    at once on this loop, in arrival order (<see cref="BinarySnapshotDecoder"/>, one per connection); the frame's JSON
    ///    part then goes through the same inline / thread-pool decode, and the section rides on its SnapshotMessage;
    ///  - results are handed to the main thread strictly in wire order (a later message waits for an
    ///    earlier one's decode), so snapshot deltas are never reordered or skipped;
    ///  - command replies and pongs also go to a priority queue the main thread reads first, so an
    ///    acknowledgment never waits behind a backlog of world updates.
    /// Sending uses one loop with a high-priority lane for commands, pings and handshakes.
    /// </summary>
    public sealed class WebSocketLink : IDisposable
    {
        public enum LinkState { Idle, Connecting, Open, Closed }

        sealed class Slot
        {
            public Task<ServerMessage> Decode;
            public ServerMessage Ready;
            public bool Completed => Ready != null || (Decode != null && Decode.IsCompleted);
            public ServerMessage Value => Ready ?? Decode.Result;
        }

        const int InlineDecodeBytes = 8192;
        const int MaxBacklog = 512;
        const int ReceiveChunk = 64 * 1024;

        readonly ConcurrentQueue<Slot> inbox = new ConcurrentQueue<Slot>();
        readonly ConcurrentQueue<ServerMessage> priority = new ConcurrentQueue<ServerMessage>();
        readonly ConcurrentQueue<byte[]> sendHigh = new ConcurrentQueue<byte[]>();
        readonly ConcurrentQueue<byte[]> sendLow = new ConcurrentQueue<byte[]>();
        readonly SemaphoreSlim sendSignal = new SemaphoreSlim(0);
        ClientWebSocket ws;
        CancellationTokenSource cts;
        long sequence;
        volatile int generation;
        volatile LinkState state = LinkState.Idle;

        public LinkState State => state;
        public string LastError { get; private set; }
        public long BytesIn => Interlocked.Read(ref bytesIn);
        public long MessagesIn => Interlocked.Read(ref messagesIn);
        /// <summary>snap-bin-v1 frames received on the current connection (reset on Connect).</summary>
        public long BinaryFramesIn => Interlocked.Read(ref binaryIn);
        /// <summary>snap-bin-v1: frames dropped (bad header / malformed section) or naming units the client does not hold.</summary>
        public long BinaryErrors => Interlocked.Read(ref binaryErrors);
        public int Backlog => inbox.Count;
        public double LastDecodeMs { get; private set; }
        long bytesIn, messagesIn, binaryIn, binaryErrors;
        int resyncWanted;

        public void Connect(Uri uri)
        {
            Dispose();
            cts = new CancellationTokenSource();
            ws = new ClientWebSocket();
            ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
            state = LinkState.Connecting;
            Interlocked.Exchange(ref binaryIn, 0);
            Interlocked.Exchange(ref resyncWanted, 0);
            var token = cts.Token;
            var socket = ws;
            int gen = ++generation;
            // the binary unit section is stateful per connection: a superseded receive loop keeps its own decoder
            var binary = new BinarySnapshotDecoder();
            Task.Run(() => Run(socket, uri, token, gen, binary));
        }

        /// <summary>
        /// Main thread: true once after the receive loop saw something that needs the server's resync (a snap-bin-v1 frame
        /// with another version or a malformed section, or records for units / routes the client does not hold).
        /// </summary>
        public bool TakeResyncRequest() => Interlocked.Exchange(ref resyncWanted, 0) != 0;

        void WantResync()
        {
            Interlocked.Increment(ref binaryErrors);
            Interlocked.Exchange(ref resyncWanted, 1);
        }

        async Task Run(ClientWebSocket socket, Uri uri, CancellationToken ct, int gen, BinarySnapshotDecoder binary)
        {
            try
            {
                await socket.ConnectAsync(uri, ct).ConfigureAwait(false);
                if (gen == generation) state = LinkState.Open;
                var sender = SendLoop(socket, ct);
                await ReceiveLoop(socket, ct, binary).ConfigureAwait(false);
                await Task.WhenAny(sender, Task.Delay(100)).ConfigureAwait(false);
            }
            catch (Exception e) when (!(e is OutOfMemoryException))
            {
                LastError = e.Message;
            }
            finally
            {
                // a superseded connection must not mark the current one closed
                if (gen == generation) state = LinkState.Closed;
                sendSignal.Release();
            }
        }

        async Task ReceiveLoop(ClientWebSocket socket, CancellationToken ct, BinarySnapshotDecoder binary)
        {
            // one reassembly buffer for the connection, rented from the shared pool and grown by doubling (CP3-NET: frames
            // are received straight into it, no intermediate copy and no MemoryStream)
            var message = ArrayPool<byte>.Shared.Rent(256 * 1024);
            try
            {
                while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
                {
                    int length = 0;
                    WebSocketReceiveResult r;
                    WebSocketMessageType type = WebSocketMessageType.Text;
                    do
                    {
                        if (message.Length - length < ReceiveChunk)
                        {
                            var bigger = ArrayPool<byte>.Shared.Rent(message.Length * 2);
                            Buffer.BlockCopy(message, 0, bigger, 0, length);
                            ArrayPool<byte>.Shared.Return(message);
                            message = bigger;
                        }
                        r = await socket.ReceiveAsync(new ArraySegment<byte>(message, length, message.Length - length), ct).ConfigureAwait(false);
                        if (r.MessageType == WebSocketMessageType.Close) return;
                        type = r.MessageType;
                        length += r.Count;
                    } while (!r.EndOfMessage);
                    Interlocked.Add(ref bytesIn, length);
                    Interlocked.Increment(ref messagesIn);
                    long seq = ++sequence;
                    var slot = new Slot();
                    if (type == WebSocketMessageType.Binary)
                    {
                        if (!ReceiveBinary(message, length, seq, slot, binary)) continue;
                    }
                    else if (length < InlineDecodeBytes)
                    {
                        var m = SafeDecode(message, 0, length, seq);
                        slot.Ready = m;
                        if (IsPriority(m)) { priority.Enqueue(m); continue; }
                    }
                    else slot.Decode = DecodeLater(message, 0, length, seq, null, 0, length);
                    inbox.Enqueue(slot);
                    // the main thread drains every frame; if it ever falls far behind, slow the socket down
                    // rather than dropping anything (TCP back-pressure reaches the server)
                    while (inbox.Count > MaxBacklog && !ct.IsCancellationRequested) await Task.Delay(2, ct).ConfigureAwait(false);
                }
            }
            finally { ArrayPool<byte>.Shared.Return(message); }
        }

        /// <summary>
        /// A snap-bin-v1 frame: check the header, decode the unit section now (it is stateful and must follow arrival
        /// order), then decode the JSON part inline or on the thread pool. False: the frame is dropped (no slot).
        /// </summary>
        bool ReceiveBinary(byte[] frame, int length, long seq, Slot slot, BinarySnapshotDecoder binary)
        {
            Interlocked.Increment(ref binaryIn);
            if (!BinarySnapshotDecoder.TryHeader(frame, length, out int flags, out int jsonAt, out int jsonLength))
            {
                // another format version (or not a snapshot frame): drop it and ask for a resync (PROTOCOL.md §2.1)
                LastError = "snap-bin-v1: dropped a frame with an unknown header (version " + (length > 1 ? frame[1] : -1) + ")";
                WantResync();
                return false;
            }
            var section = BinaryUnitSection.Rent();
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            int unitsAt = jsonAt + jsonLength;
            try { binary.Decode(frame, unitsAt, length - unitsAt, flags, section); }
            catch (Exception e) when (!(e is OutOfMemoryException))
            {
                section.Release();
                WantResync();
                slot.Ready = new ServerMessage { T = "decode-error", Error = e.Message, Bytes = length, Sequence = seq };
                return true;
            }
            if (binary.Unknown > 0) WantResync();   // PROTOCOL.md §2.7: records were skipped; one resync request
            double sectionMs = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            if (jsonLength < InlineDecodeBytes) slot.Ready = Attach(SafeDecode(frame, jsonAt, jsonLength, seq), section, sectionMs, length);
            else slot.Decode = DecodeLater(frame, jsonAt, jsonLength, seq, section, sectionMs, length);
            return true;
        }

        /// <summary>Thread pool decode of a large message from a pooled copy of its bytes (the reassembly buffer is reused at once).</summary>
        Task<ServerMessage> DecodeLater(byte[] source, int offset, int count, long seq, BinaryUnitSection section, double sectionMs, int frameBytes)
        {
            var copy = ArrayPool<byte>.Shared.Rent(Math.Max(1, count));
            Buffer.BlockCopy(source, offset, copy, 0, count);
            return Task.Run(() =>
            {
                try
                {
                    var m = SafeDecode(copy, 0, count, seq);
                    return section != null ? Attach(m, section, sectionMs, frameBytes) : m;
                }
                finally { ArrayPool<byte>.Shared.Return(copy); }
            });
        }

        /// <summary>Hang a decoded unit section on its frame's snapshot (the JSON part must be a 't':'s' message).</summary>
        ServerMessage Attach(ServerMessage m, BinaryUnitSection section, double sectionMs, int frameBytes)
        {
            m.Bytes = frameBytes;
            m.DecodeMs += sectionMs;
            if (m.Snapshot != null) m.Snapshot.Binary = section;
            else
            {
                // a JSON part that failed to decode or is not a snapshot: the units in it are lost, so ask for a resync
                section.Release();
                WantResync();
            }
            return m;
        }

        static bool IsPriority(ServerMessage m) => m.T == "pong" || (m.Rid >= 0 && (m.T == "ack" || m.T == "error"));

        static ServerMessage SafeDecode(byte[] utf8, int offset, int count, long seq)
        {
            try
            {
                var m = ProtocolDecoder.Decode(utf8, offset, count);
                m.Sequence = seq;
                return m;
            }
            catch (Exception e)
            {
                return new ServerMessage { T = "decode-error", Error = e.Message, Bytes = count, Sequence = seq };
            }
        }

        async Task SendLoop(ClientWebSocket socket, CancellationToken ct)
        {
            try
            {
                while (!ct.IsCancellationRequested && socket.State == WebSocketState.Open)
                {
                    await sendSignal.WaitAsync(ct).ConfigureAwait(false);
                    while (sendHigh.TryDequeue(out var hi) || sendLow.TryDequeue(out hi))
                        await socket.SendAsync(new ArraySegment<byte>(hi), WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
                }
            }
            catch (Exception e) when (!(e is OutOfMemoryException)) { LastError = e.Message; }
        }

        public void Send(string json, bool high)
        {
            var bytes = Encoding.UTF8.GetBytes(json);
            (high ? sendHigh : sendLow).Enqueue(bytes);
            sendSignal.Release();
        }

        /// <summary>
        /// Main thread: hand over decoded messages. Priority replies first, then wire-order messages whose
        /// decode has finished, stopping at the first one still decoding or when the budget is spent
        /// (the rest are handled next frame, never dropped).
        /// </summary>
        public int Drain(Action<ServerMessage> handler, double budgetMs)
        {
            int handled = 0;
            while (priority.TryDequeue(out var p)) { handler(p); handled++; }
            var start = System.Diagnostics.Stopwatch.GetTimestamp();
            double tickMs = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            while (inbox.TryPeek(out var slot) && slot.Completed)
            {
                inbox.TryDequeue(out _);
                var m = slot.Value;
                LastDecodeMs = m.DecodeMs;
                handler(m);
                handled++;
                if ((System.Diagnostics.Stopwatch.GetTimestamp() - start) * tickMs > budgetMs) break;
            }
            return handled;
        }

        public void Dispose()
        {
            try { cts?.Cancel(); } catch (ObjectDisposedException) { }
            try { ws?.Abort(); ws?.Dispose(); } catch (Exception) { }
            ws = null;
            while (inbox.TryDequeue(out _)) { }
            while (priority.TryDequeue(out _)) { }
            while (sendHigh.TryDequeue(out _)) { }
            while (sendLow.TryDequeue(out _)) { }
            state = LinkState.Idle;
        }
    }
}
