using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using NoteServer.Models;
using NoteServer.Protocols;

namespace NoteServer
{
    class Program
    {
        static readonly IPAddress host = IPAddress.Any;
        const int port = 8888;
        static List<Note> database = new List<Note>();
        static readonly object dbLock = new object();
        static List<TcpClient> connectedClients = new List<TcpClient>();

        static async Task Main(string[] args)
        {
            lock (dbLock)
            {
                database.Add(new Note { Title = "Start", Created = "2025-01-01", Encrypted = true, Body = ServerCrypto.Encrypt("Baza danych inicjalizowana."), Tags = new List<string> { "sys" }, Version = 1 });
            }

            TcpListener listener = new TcpListener(host, port);
            listener.Start();
            Console.WriteLine("Serwer aktywny. Komendy: 'update' (wymusza pobranie notatek u klientow).");

            _ = Task.Run(AdminConsoleLoop);

            while (true)
            {
                TcpClient client = await listener.AcceptTcpClientAsync();
                lock (connectedClients) { connectedClients.Add(client); }
                _ = HandleClientAsync(client);
            }
        }

        static async Task AdminConsoleLoop()
        {
            while (true)
            {
                string cmd = Console.ReadLine();
                if (cmd == "update")
                {
                    Console.WriteLine("[ADMIN] Wysyłanie sygnału odświeżenia do wszystkich...");
                    await BroadcastToAll(Protocol4P.TYPE_UPDATE, "{}");
                }
            }
        }

        static async Task BroadcastToAll(byte type, string json)
        {
            List<TcpClient> clientsSnapshot;
            lock (connectedClients) { clientsSnapshot = new List<TcpClient>(connectedClients); }

            foreach (var client in clientsSnapshot)
            {
                if (!client.Connected) continue;
                try
                {
                    var stream = client.GetStream();
                    await Protocol4P.SendFrameAsync(stream, type, json);
                }
                catch { /* Ignoruj błędy sieciowe przy broadcaście */ }
            }
        }

        static async Task HandleClientAsync(TcpClient client)
        {
            string ip = client.Client.RemoteEndPoint?.ToString();
            Console.WriteLine($"[+] Połączono: {ip}");

            try
            {
                using (NetworkStream stream = client.GetStream())
                {
                    await Protocol4P.SendFrameAsync(stream, Protocol4P.TYPE_MSG, JsonSerializer.Serialize(new { info = "Polaczono. Synchronizacja..." }));
                    await SendAllNotesToClient(stream);

                    while (true)
                    {
                        var frame = await Protocol4P.ReadFrameAsync(stream);
                        if (frame == null) break;

                        if (frame.Type == Protocol4P.TYPE_REQ)
                        {
                            Console.WriteLine($"[*] Klient {ip} żąda pełnej synchronizacji.");
                            await SendAllNotesToClient(stream);
                        }
                        else if (frame.Type == Protocol4P.TYPE_NOTE)
                        {
                            var receivedNote = JsonSerializer.Deserialize<Note>(frame.JsonPayload);
                            Note noteToBroadcast = null;

                            lock (dbLock)
                            {
                                var existing = database.FirstOrDefault(n => n.Title == receivedNote.Title);
                                if (existing != null)
                                {
                                    existing.Body = receivedNote.Body;
                                    existing.Tags = receivedNote.Tags;
                                    existing.Version++;
                                    noteToBroadcast = existing;
                                    Console.WriteLine($"[*] UPDATE: {existing.Title}");
                                }
                                else
                                {
                                    database.Add(receivedNote);
                                    noteToBroadcast = receivedNote;
                                    Console.WriteLine($"[*] NEW: {receivedNote.Title}");
                                }
                            }

                            string json = JsonSerializer.Serialize(noteToBroadcast);
                            await BroadcastToAll(Protocol4P.TYPE_NOTE, json);

                            await Protocol4P.SendFrameAsync(stream, Protocol4P.TYPE_MSG, JsonSerializer.Serialize(new { info = "Zapisano i rozgloszono." }));
                        }
                        else if (frame.Type == Protocol4P.TYPE_DELETE)
                        {
                            var noteToDelete = JsonSerializer.Deserialize<Note>(frame.JsonPayload);
                            bool deleted = false;

                            lock (dbLock)
                            {
                                var existing = database.FirstOrDefault(n => n.Title == noteToDelete.Title);
                                if (existing != null)
                                {
                                    database.Remove(existing);
                                    deleted = true;
                                    Console.WriteLine($"[-] USUNIĘTO: {existing.Title}");
                                }
                            }

                            if (deleted)
                            {
                                await BroadcastToAll(Protocol4P.TYPE_DELETE, JsonSerializer.Serialize(noteToDelete));
                            }
                        }
                    }
                }
            }
            catch (Exception ex) { Console.WriteLine($"Err {ip}: {ex.Message}"); }
            finally { lock (connectedClients) { connectedClients.Remove(client); } }
        }

        static async Task SendAllNotesToClient(NetworkStream stream)
        {
            List<Note> snapshot;
            lock (dbLock) { snapshot = new List<Note>(database); }
            foreach (var note in snapshot)
            {
                string json = JsonSerializer.Serialize(note);
                await Protocol4P.SendFrameAsync(stream, Protocol4P.TYPE_NOTE, json);
                await Task.Delay(20);
            }
        }
    }
}