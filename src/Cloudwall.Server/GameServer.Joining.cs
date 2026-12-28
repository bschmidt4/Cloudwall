using System.Security.Cryptography;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>Who may come in: the password, and whether a name is theirs.</summary>
public sealed partial class GameServer
{
    private const int WrongTries = 5;
    private const uint TriesFor = 60 * SimConfig.TickRate;

    /// <param name="Words">What they have to sign, or null while nothing was asked.</param>
    private sealed record Greeting(string Name, Guise? Guise, byte[] Key, byte[] Words);

    /// <summary>Those who said who they are, and have yet to prove it.</summary>
    private readonly Dictionary<int, Greeting> _greetings = [];
    private readonly Dictionary<string, (int Count, uint Since)> _wrongTries = [];
    private readonly byte[] _salt = RandomNumberGenerator.GetBytes(PlayerKey.SaltSize);
    private byte[]? _password;

    private bool HasPassword => !string.IsNullOrWhiteSpace(_options.Password);

    private bool OnHello(int peer, ref PacketReader r)
    {
        ushort version = r.UInt16();
        string name = r.String(SimConfig.MaxNameLength * 4).Trim();
        // Older versions say less, or something else, and should still hear that they are old.
        if (!r.Failed && _waiting.ContainsKey(peer) && version != SimConfig.ProtocolVersion)
        {
            Refuse(peer, "Your game is a different version from the server. Please update.");
            return true;
        }
        var wanted = r.Bytes(Guise.Size);
        var guise = Guise.Parse(wanted);
        byte[] key = r.Bytes(PlayerKey.Size).ToArray();
        if (!r.Complete || guise == null && wanted.Length > 0 || key.Length is not (0 or PlayerKey.Size) || !_waiting.ContainsKey(peer) || _greetings.ContainsKey(peer))
            return false;
        if (!PlayerName.IsValid(name))
        {
            Refuse(peer, PlayerName.Rule);
            return true;
        }
        if (TooManyTries(_net.AddressOf(peer)))
        {
            Refuse(peer, "Too many wrong passwords. Wait a minute.");
            return true;
        }
        if (key.Length == 0 && _options.NamesNeedKeys)
        {
            Refuse(peer, "Your game did not say who you are. Please update.");
            return true;
        }
        if (key.Length == 0 && !HasPassword)
        {
            if (NameIsFree(peer, name, ""))
                Enter(peer, name, guise, "");
            return true;
        }
        byte[] nonce = RandomNumberGenerator.GetBytes(PlayerKey.NonceSize);
        _greetings[peer] = new Greeting(name, guise, key, PlayerKey.Words(nonce, name, key));
        _writer.Begin(MessageType.Challenge).Bytes(nonce);
        _writer.Bytes(HasPassword ? _salt : []);
        Send(peer, Delivery.Reliable);
        return true;
    }

    private bool OnProve(int peer, ref PacketReader r)
    {
        var proof = r.Bytes(PlayerKey.ProofSize);
        var signature = r.Bytes(PlayerKey.Size);
        if (!r.Complete || !_greetings.Remove(peer, out var said))
            return false;
        if (HasPassword)
        {
            string address = _net.AddressOf(peer);
            // Several could be tried at once, so they are counted here again.
            if (TooManyTries(address))
            {
                Refuse(peer, "Too many wrong passwords. Wait a minute.");
                return true;
            }
            if (proof.Length == 0)
            {
                Refuse(peer, "This server needs a password.");
                return true;
            }
            _password ??= PlayerKey.Stretch(_options.Password!, _salt);
            if (!CryptographicOperations.FixedTimeEquals(PlayerKey.Prove(_password, said.Words), proof))
            {
                _wrongTries[address] = _wrongTries.TryGetValue(address, out var before) && CurrentTick - before.Since < TriesFor ? (before.Count + 1, before.Since) : (1, CurrentTick);
                Refuse(peer, "That password is wrong.");
                return true;
            }
        }
        if (said.Key.Length > 0 && !PlayerKey.Signed(said.Key, said.Words, signature))
        {
            Refuse(peer, "Your game could not prove who you are.");
            return true;
        }
        string identity = Convert.ToBase64String(said.Key);
        if (NameIsFree(peer, said.Name, identity))
            Enter(peer, said.Name, said.Guise, identity);
        return true;
    }

    /// <summary>Whether a name belongs to nobody, or to whoever has this key, and they are not banned. Otherwise they are sent away.</summary>
    private bool NameIsFree(int peer, string name, string identity)
    {
        string key = PlayerRecord.KeyOf(name);
        // Whoever only just joined for the first time is not in the book yet.
        string owner = _byPeer.Values.FirstOrDefault(p => p.Key == key)?.Identity is { Length: > 0 } here ? here : _book.Find(key)?.Identity ?? "";
        if (owner == "" || owner == identity)
        {
            if (BanOn(peer, name, identity) is not { } why)
                return true;
            Refuse(peer, why);
            return false;
        }
        Refuse(peer, "That name belongs to another computer. Choose another one, or ask the admin to free it.");
        return false;
    }

    private bool TooManyTries(string address)
    {
        if (!_wrongTries.TryGetValue(address, out var tries))
            return false;
        if (CurrentTick - tries.Since < TriesFor)
            return tries.Count >= WrongTries;
        _wrongTries.Remove(address);
        return false;
    }

    private void Refuse(int peer, string why)
    {
        _waiting.Remove(peer);
        _greetings.Remove(peer);
        _net.Disconnect(peer, why);
    }
}
