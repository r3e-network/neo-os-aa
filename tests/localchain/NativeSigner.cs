// Local Neo Express test key. No private material is read from disk or sent to the test runner.
using Neo.Wallets;
using System;
using System.Security.Cryptography;

if (args.Length != 1 || !byte.TryParse(args[0], out byte scheme) || scheme is not (3 or 8))
    throw new ArgumentException("Expected UOV-Is-pkc or SQIsign-I.");

var key = KeyPair.Create(scheme);
try
{
    Console.WriteLine(Convert.ToBase64String(key.PublicKeyBytes));
    for (int i = 0; i < 2 && Console.ReadLine() is string hex; i++)
    {
        if (hex.Length != 64) throw new FormatException("Expected one 32-byte digest.");
        Console.WriteLine(Convert.ToBase64String(key.Sign(Convert.FromHexString(hex))));
    }
}
finally
{
    CryptographicOperations.ZeroMemory(key.PrivateKey);
}
