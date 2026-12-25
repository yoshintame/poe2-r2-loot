using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace TelefonApp
{
    public sealed class Pin
    {
        private const int Length = 6, Rounds = 60000;
        private readonly byte[] _salt, _hash;
        private string _typed = "";

        public Pin() : this("EzNAWHbCuRzF/D4hUsjqmA==", "GUoh0RTFD7Umej3y2sNTEOmV/UzAf8wnYThPDqmawXI=") { }

        public Pin(string salt, string hash)
        {
            _salt = Convert.FromBase64String(salt);
            _hash = Convert.FromBase64String(hash);
        }

        public static string Hash(string pin, byte[] salt)
        {
            using (Rfc2898DeriveBytes d = new Rfc2898DeriveBytes(Encoding.UTF8.GetBytes(pin), salt, Rounds, HashAlgorithmName.SHA256)) { return Convert.ToBase64String(d.GetBytes(32)); }
        }

        public bool Type(char key)
        {
            if (key < '0' || key > '9') { _typed = ""; return false; }
            _typed += key;
            if (_typed.Length > Length) { _typed = _typed.Substring(1); }
            if (_typed.Length < Length || !Convert.FromBase64String(Hash(_typed, _salt)).SequenceEqual(_hash)) { return false; }
            _typed = "";
            return true;
        }
    }
}
