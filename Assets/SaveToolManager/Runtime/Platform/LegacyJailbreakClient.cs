using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SaveToolManager.Platform
{
    // Same client protocol as Spectrum PS5. The local etaHEN
    // service performs the operation; sending a request does not confirm access.
    internal static class LegacyJailbreakClient
    {
        internal const string RequestPath = "/download0/etahen_jailbreak";
        internal const string SystemLibraryPath = "/system/common/lib";
        const int LegacyPort = 9028;

        internal static bool HasSystemAccess()
        {
            return Directory.Exists(SystemLibraryPath);
        }

        internal static async Task<bool> RequestAsync(int pid, string titleId,
            Action<string> log, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if (pid <= 0) throw new InvalidOperationException("PID nativo invalido.");
            bool wroteFile = false;
            try
            {
                WriteFileRequest(RequestPath, pid, titleId);
                wroteFile = true;
                log("Pedido gravado em " + RequestPath + ". Aguardando confirmacao.");
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                log("Pedido por arquivo indisponivel: " + ex.Message);
            }

            // A writable trigger file alone does not mean a monitor is running.
            // Try the socket too if the file monitor has not granted access.
            if (wroteFile && await WaitForAccessAsync(2000, cancellation).ConfigureAwait(false))
                return true;
            if (HasSystemAccess()) return true;

            bool acknowledged = await SendSocketAsync(pid, titleId, LegacyPort, 3000,
                cancellation).ConfigureAwait(false);
            log(acknowledged
                ? "Pedido enviado ao LegacyJB pela porta 9028. Aguardando confirmacao."
                : "LegacyJB nao confirmou o pedido pela porta 9028.");
            return await WaitForAccessAsync(8000, cancellation).ConfigureAwait(false);
        }

        internal static void WriteFileRequest(string path, int pid, string titleId)
        {
            ValidateRequest(pid, titleId);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string json = "{\"PID\":\"" + pid.ToString(CultureInfo.InvariantCulture) +
                "\",\"TitleID\":\"" + titleId + "\"}";
            File.WriteAllText(path, json, Encoding.ASCII);
        }

        internal static async Task<bool> SendSocketAsync(int pid, string titleId, int port,
            int timeoutMs, CancellationToken cancellation)
        {
            byte[] payload = BuildCommand(pid, titleId);
            cancellation.ThrowIfCancellationRequested();
            using (var client = new TcpClient())
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                deadline.CancelAfter(timeoutMs);
                // Send/ReceiveTimeout do not bound async I/O. Closing the socket
                // also interrupts a stalled connect, write or partial response.
                using (deadline.Token.Register(() => client.Close()))
                {
                    try
                    {
                        await client.ConnectAsync("127.0.0.1", port).ConfigureAwait(false);
                        deadline.Token.ThrowIfCancellationRequested();
                        using (NetworkStream stream = client.GetStream())
                        {
                            await stream.WriteAsync(payload, 0, payload.Length, deadline.Token)
                                .ConfigureAwait(false);
                            byte[] header = new byte[16];
                            int received = 0;
                            while (received < header.Length)
                            {
                                int count = await stream.ReadAsync(header, received,
                                    header.Length - received, deadline.Token).ConfigureAwait(false);
                                if (count == 0) return false;
                                received += count;
                            }
                            int result = BitConverter.ToInt32(header, 12);
                            return result == 0 || result == -1337;
                        }
                    }
                    catch (Exception ex) when (ex is SocketException || ex is IOException ||
                        ex is ObjectDisposedException || ex is OperationCanceledException)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        return false;
                    }
                }
            }
        }

        static async Task<bool> WaitForAccessAsync(int timeoutMs, CancellationToken cancellation)
        {
            var timer = Stopwatch.StartNew();
            do
            {
                cancellation.ThrowIfCancellationRequested();
                if (HasSystemAccess()) return true;
                await Task.Delay(250, cancellation).ConfigureAwait(false);
            } while (timer.ElapsedMilliseconds < timeoutMs);
            return HasSystemAccess();
        }

        internal static byte[] BuildCommand(int pid, string titleId)
        {
            ValidateRequest(pid, titleId);
            // Four little-endian int32 fields followed by two 0x500 byte strings.
            byte[] buffer = new byte[2576];
            PutInt(buffer, 0, unchecked((int)0xDEADBEEF));
            PutInt(buffer, 4, 5);
            PutInt(buffer, 8, pid);
            PutInt(buffer, 12, -1337);
            Encoding.ASCII.GetBytes(titleId, 0, titleId.Length, buffer, 16);
            return buffer;
        }

        static void PutInt(byte[] buffer, int offset, int value)
        {
            for (int i = 0; i < 4; i++) buffer[offset + i] = (byte)(value >> (i * 8));
        }

        static void ValidateRequest(int pid, string titleId)
        {
            if (pid <= 0) throw new ArgumentOutOfRangeException(nameof(pid));
            if (titleId == null || titleId.Length != 9)
                throw new ArgumentException("Title ID invalido.", nameof(titleId));
            for (int i = 0; i < titleId.Length; i++)
            {
                char c = titleId[i];
                if (i < 4 ? c < 'A' || c > 'Z' : c < '0' || c > '9')
                    throw new ArgumentException("Title ID invalido.", nameof(titleId));
            }
        }
    }
}
