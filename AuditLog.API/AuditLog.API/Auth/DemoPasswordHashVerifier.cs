using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace AuditLog.API.Auth;

public static class DemoPasswordHashVerifier
{
    private const int MinimumIterations = 210_000;
    private const int MaximumIterations = 1_000_000;
    private const int SaltLength = 16;
    private const int HashLength = 32;

    public static bool Verify(string password, string encodedHash)
    {
        var parts = encodedHash.Split('$');
        if (parts.Length != 4 ||
            !string.Equals(parts[0], "v1", StringComparison.Ordinal) ||
            !int.TryParse(
                parts[1],
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var iterations) ||
            iterations < MinimumIterations ||
            iterations > MaximumIterations)
        {
            throw new InvalidOperationException(
                "A demo-user password hash has an unsupported format.");
        }

        byte[] salt;
        byte[] expectedHash;
        try
        {
            salt = Convert.FromBase64String(parts[2]);
            expectedHash = Convert.FromBase64String(parts[3]);
        }
        catch (FormatException exception)
        {
            throw new InvalidOperationException(
                "A demo-user password hash has an unsupported format.",
                exception);
        }

        if (salt.Length < SaltLength || expectedHash.Length != HashLength)
        {
            throw new InvalidOperationException(
                "A demo-user password hash has an unsupported format.");
        }

        var actualHash = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password),
            salt,
            iterations,
            HashAlgorithmName.SHA256,
            HashLength);

        return CryptographicOperations.FixedTimeEquals(
            actualHash,
            expectedHash);
    }
}
