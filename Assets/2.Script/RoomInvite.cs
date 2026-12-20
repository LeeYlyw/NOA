using System;
using System.Net;
using System.Net.Sockets;
using System.Text;

public static class RoomInvite
{
    private static string Prefix => "NOA" + NetworkClient.ProtocolVersion + "-";

    public static bool IsIPv4(string address)
    {
        return IPAddress.TryParse(address, out IPAddress ip) &&
            ip.AddressFamily == AddressFamily.InterNetwork &&
            !ip.Equals(IPAddress.Any) && !ip.Equals(IPAddress.Broadcast) &&
            ip.GetAddressBytes()[0] < 224;
    }

    public static bool TryCreate(string address, int port, string roomCode, out string invite)
    {
        invite = "";
        if (!IsIPv4(address) || port < 1 || port > 65535 || !ValidRoomCode(roomCode)) return false;
        byte[] ip = IPAddress.Parse(address).GetAddressBytes();
        byte[] code = Encoding.ASCII.GetBytes(roomCode);
        byte[] payload = new byte[6 + code.Length];
        Buffer.BlockCopy(ip, 0, payload, 0, 4);
        payload[4] = (byte)(port >> 8);
        payload[5] = (byte)port;
        Buffer.BlockCopy(code, 0, payload, 6, code.Length);
        invite = Prefix + Convert.ToBase64String(payload).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return true;
    }

    public static bool TryDecode(string invite, out string address, out int port, out string roomCode)
    {
        address = ""; port = 0; roomCode = "";
        invite = invite?.Trim();
        if (string.IsNullOrEmpty(invite) || invite.Length > 110 ||
            !invite.StartsWith(Prefix, StringComparison.Ordinal)) return false;
        string encoded = invite.Substring(Prefix.Length).Replace('-', '+').Replace('_', '/');
        string padded = encoded.PadRight((encoded.Length + 3) / 4 * 4, '=');
        byte[] payload;
        try { payload = Convert.FromBase64String(padded); }
        catch (FormatException) { return false; }
        if (payload.Length < 7 || payload.Length > 70) return false;
        address = new IPAddress(new byte[] { payload[0], payload[1], payload[2], payload[3] }).ToString();
        port = (payload[4] << 8) | payload[5];
        roomCode = Encoding.ASCII.GetString(payload, 6, payload.Length - 6);
        // Re-encode to reject invalid bytes, hidden whitespace, and ambiguous encodings.
        return TryCreate(address, port, roomCode, out string canonical) && canonical == invite;
    }

    private static bool ValidRoomCode(string value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 64) return false;
        foreach (char c in value)
            if (!(c >= '0' && c <= '9' || c >= 'A' && c <= 'Z' || c >= 'a' && c <= 'z')) return false;
        return true;
    }
}
