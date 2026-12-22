using System.Numerics;
using System.Security.Cryptography;

namespace HmmReborn.Api.Discord;

/// <summary>
/// Ed25519 signature check (RFC 8032, section 5.1.7), only to verify the requests Discord sends to /discord/interactions.
/// .NET 8 has no Ed25519; this avoids a package. Plain BigInteger math: a few milliseconds per check, enough for button
/// clicks. Verification only (no secrets here, so timing doesn't matter).
/// </summary>
public static class Ed25519
{
    private static readonly BigInteger Q = BigInteger.Pow(2, 255) - 19;
    private static readonly BigInteger L = BigInteger.Pow(2, 252) + BigInteger.Parse("27742317777372353535851937790883648493");
    private static readonly BigInteger D = Mod(-121665 * Inv(121666));
    private static readonly BigInteger I = BigInteger.ModPow(2, (Q - 1) / 4, Q);
    private static readonly Point B = BasePoint();

    private readonly record struct Point(BigInteger X, BigInteger Y, BigInteger Z, BigInteger T);

    private static BigInteger Mod(BigInteger a) { a %= Q; return a.Sign < 0 ? a + Q : a; }
    private static BigInteger Inv(BigInteger a) => BigInteger.ModPow(Mod(a), Q - 2, Q);

    private static Point Add(Point p, Point r)
    {
        BigInteger a = Mod((p.Y - p.X) * (r.Y - r.X)), b = Mod((p.Y + p.X) * (r.Y + r.X));
        BigInteger c = Mod(p.T * 2 * D * r.T), d = Mod(p.Z * 2 * r.Z);
        BigInteger e = b - a, f = d - c, g = d + c, h = b + a;
        return new Point(Mod(e * f), Mod(g * h), Mod(f * g), Mod(e * h));
    }

    private static Point Mul(BigInteger s, Point p)
    {
        var q = new Point(0, 1, 1, 0);
        while (s > 0)
        {
            if (!s.IsEven) q = Add(q, p);
            p = Add(p, p);
            s >>= 1;
        }
        return q;
    }

    private static bool Same(Point p, Point r) =>
        Mod(p.X * r.Z - r.X * p.Z) == 0 && Mod(p.Y * r.Z - r.Y * p.Z) == 0;

    private static BigInteger? RecoverX(BigInteger y, int sign)
    {
        if (y >= Q) return null;
        BigInteger x2 = Mod((y * y - 1) * Inv(D * y * y + 1));
        if (x2 == 0) return sign == 1 ? null : 0;
        BigInteger x = BigInteger.ModPow(x2, (Q + 3) / 8, Q);
        if (Mod(x * x - x2) != 0) x = Mod(x * I);
        if (Mod(x * x - x2) != 0) return null;
        if ((int)(x & 1) != sign) x = Q - x;
        return x;
    }

    private static Point? Decode(ReadOnlySpan<byte> s)
    {
        if (s.Length != 32) return null;
        var bytes = s.ToArray();
        int sign = bytes[31] >> 7;
        bytes[31] &= 0x7f;
        var y = new BigInteger(bytes, isUnsigned: true, isBigEndian: false);
        BigInteger? x = RecoverX(y, sign);
        if (x == null) return null;
        return new Point(x.Value, y, 1, Mod(x.Value * y));
    }

    private static Point BasePoint()
    {
        BigInteger y = Mod(4 * Inv(5));
        BigInteger x = RecoverX(y, 0)!.Value;
        return new Point(x, y, 1, Mod(x * y));
    }

    public static bool Verify(byte[] publicKey, byte[] message, byte[] signature)
    {
        if (publicKey.Length != 32 || signature.Length != 64) return false;
        Point? a = Decode(publicKey), r = Decode(signature.AsSpan(0, 32));
        if (a == null || r == null) return false;
        var s = new BigInteger(signature.AsSpan(32, 32), isUnsigned: true, isBigEndian: false);
        if (s >= L) return false;
        byte[] h = SHA512.HashData([.. signature.AsSpan(0, 32), .. publicKey, .. message]);
        var k = new BigInteger(h, isUnsigned: true, isBigEndian: false) % L;
        return Same(Mul(s, B), Add(r.Value, Mul(k, a.Value)));
    }
}
