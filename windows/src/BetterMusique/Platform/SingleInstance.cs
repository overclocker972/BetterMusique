using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using BetterMusique.Core.Util;

namespace BetterMusique.Platform;

/// <summary>
/// Une seule instance de BetterMusique par session : la seconde (raccourci, démarrage automatique…)
/// demande à la première de se montrer, puis s'arrête.
/// </summary>
public static class SingleInstance
{
    static Mutex? mutex;
    static CancellationTokenSource? listening;

    static string Id
    {
        get
        {
            // Propre à l'utilisateur et au dossier de données (une instance de test ne bloque pas la vraie).
            var key = Environment.UserName + "|" + (Environment.GetEnvironmentVariable("BM_SUPPORT_DIR") ?? "");
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..16];
            return "BetterMusique-" + hash;
        }
    }

    public static bool TryAcquire()
    {
        try
        {
            mutex = new Mutex(true, OperatingSystem.IsWindows() ? @"Local\" + Id : Id, out var created);
            if (!created) { mutex.Dispose(); mutex = null; }
            return created;
        }
        catch (Exception e)
        {
            Log.Write("instance unique : " + e.Message);
            return true;
        }
    }

    public static void Release()
    {
        listening?.Cancel();
        try { mutex?.ReleaseMutex(); } catch { }
        mutex?.Dispose();
        mutex = null;
    }

    public const byte Show = 1, ShowScreenSaverSettings = 2;

    /// <summary>Réveille l'instance déjà ouverte (<see cref="Show"/>, ou <see cref="ShowScreenSaverSettings"/>).</summary>
    public static void ActivateExisting(byte request = Show)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", Id, PipeDirection.Out);
            client.Connect(1500);
            client.WriteByte(request);
        }
        catch (Exception e) { Log.Write("activation : " + e.Message); }
    }

    /// <summary>Écoute les demandes d'activation des instances suivantes.</summary>
    public static void Listen(Action<byte> activate)
    {
        listening = new CancellationTokenSource();
        var ct = listening.Token;
        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(Id, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    await server.WaitForConnectionAsync(ct);
                    var buffer = new byte[1];
                    var n = await server.ReadAsync(buffer, ct);
                    activate(n > 0 ? buffer[0] : Show);
                }
                catch (OperationCanceledException) { return; }
                catch (Exception e)
                {
                    Log.Write("écoute activation : " + e.Message);
                    try { await Task.Delay(1000, ct); } catch { return; }
                }
            }
        }, ct);
    }
}
