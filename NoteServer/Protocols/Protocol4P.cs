using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

namespace NoteServer.Protocols
{
    public static class Protocol4P
    {
        public const byte TYPE_NOTE = 0x01;
        public const byte TYPE_MSG = 0x02;
        public const byte TYPE_ERROR = 0x03;
        public const byte TYPE_UPDATE = 0x04;
        public const byte TYPE_REQ = 0x05;
        public const byte TYPE_DELETE = 0x06;
        public const byte TYPE_END = 0xFF;

        public static async Task SendFrameAsync(NetworkStream stream, byte type, string jsonPayload)
        {
            byte[] payloadBytes = Encoding.UTF8.GetBytes(jsonPayload);
            ushort length = (ushort)payloadBytes.Length;
            if (payloadBytes.Length > 65535) throw new InvalidOperationException("Payload too large");

            byte[] header = new byte[3];
            header[0] = (byte)(length >> 8);
            header[1] = (byte)(length & 0xFF);
            header[2] = type;

            await stream.WriteAsync(header);
            if (payloadBytes.Length > 0) await stream.WriteAsync(payloadBytes);
        }

        public static async Task<Frame?> ReadFrameAsync(NetworkStream stream)
        {
            byte[] header = new byte[3];
            int read = 0;
            while (read < 3)
            {
                int r = await stream.ReadAsync(header, read, 3 - read);
                if (r == 0) return null;
                read += r;
            }
            ushort len = (ushort)((header[0] << 8) | header[1]);
            byte type = header[2];

            byte[] payload = new byte[len];
            read = 0;
            while (read < len)
            {
                int r = await stream.ReadAsync(payload, read, len - read);
                if (r == 0) return null;
                read += r;
            }
            return new Frame { Type = type, JsonPayload = Encoding.UTF8.GetString(payload) };
        }
        public class Frame { public byte Type; public string JsonPayload; }
    }
}
