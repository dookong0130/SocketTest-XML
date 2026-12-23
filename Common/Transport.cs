using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using System.Threading;
namespace SocketTest
{
    // TCP 수신 단위와 XML 메시지 단위는 다르므로 바이트를 누적한다.
    public sealed class FrameParser
    {
        readonly List<byte> bytes = new List<byte>();
        bool inside;
        public IEnumerable<byte[]> Feed(byte[] buffer, int count)
        {
            for (int i = 0; i<count; i++)
            {
                byte b = buffer[i];
                if (b == 2)
                {
                    bytes.Clear();
                    inside = true;
                }
                else if (b == 3 && inside)
                {
                    inside = false;
                    var result = bytes.ToArray();
                    bytes.Clear();
                    yield return result;
                }
                else if (inside)
                {
                    bytes.Add(b);
                    if (bytes.Count > 4*1024*1024)
                    {
                        throw new InvalidOperationException("Frame exceeds 4 MB");
                    }
                }
            }
        }
    }
    // 연결마다 독립적인 파서와 송신 잠금을 유지한다.
    public sealed class Session : IDisposable
    {
        readonly TcpClient client;
        readonly NetworkStream stream;
        readonly Encoding encoding;
        readonly SemaphoreSlim sendLock = new SemaphoreSlim(1, 1);
        int closed;
        public Session(TcpClient c, Encoding e)
        {
            client = c;
            encoding = e;
            stream = c.GetStream();
        }
        public async Task ReadAsync(Func<Session, string, Task> received, Action<string> log)
        {
            var parser = new FrameParser();
            var buffer = new byte[8192];
            while (true)
            {
                int n = await stream.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false);
                if (n == 0)
                {
                    return;
                }
                foreach (var frame in parser.Feed(buffer, n))
                {
                    string xml;
                    try
                    {
                        xml = encoding.GetString(frame);
                    }
                    catch (DecoderFallbackException ex)
                    {
                        log(ex.Message);
                        continue;
                    }
                    await received(this, xml).ConfigureAwait(false);
                }
            }
        }
        public async Task SendAsync(string xml)
        {
            if (xml.IndexOfAny(new[]
            {
                '\u0002','\u0003'
            }
            ) >= 0)
            {
                throw new ArgumentException("XML contains STX/ETX");
            }
            byte[] data = encoding.GetBytes("\u0002"+xml+"\u0003");
            if (data.Length > 4*1024*1024+2)
            {
                throw new ArgumentException("Frame too large");
            }
            await sendLock.WaitAsync().ConfigureAwait(false);
            try
            {
                if (closed != 0)
                {
                    throw new InvalidOperationException("Disconnected");
                }
                var write = stream.WriteAsync(data, 0, data.Length);
                if (await Task.WhenAny(write, Task.Delay(5000)).ConfigureAwait(false) != write)
                {
                    Dispose();
                    try
                    {
                        await write.ConfigureAwait(false);
                    }
                    catch
                    {
                    }
                    throw new TimeoutException("Send timeout");
                }
                await write.ConfigureAwait(false);
            }
            finally
            {
                sendLock.Release();
            }
        }
        public void Dispose()
        {
            if (Interlocked.Exchange(ref closed, 1) == 0)
            {
                client.Close();
            }
        }
    }
}
