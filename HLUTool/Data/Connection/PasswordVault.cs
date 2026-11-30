// HLUTool is used to view and maintain habitat and land use GIS data.
// Copyright © 2025-2026 Andy Foy Consulting
//
// This file is part of HLUTool.
//
// HLUTool is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// HLUTool is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with HLUTool.  If not, see <http://www.gnu.org/licenses/>.

using System;
using System.Runtime.InteropServices;
using System.Text;

namespace HLU.Data.Connection
{
    /// <summary>
    /// Protects database passwords for storage in user settings using Windows DPAPI
    /// (current user scope) via crypt32.dll, so no additional assembly is required.
    /// The connection key is used as entropy so a stored password can only be decrypted
    /// for the connection it was saved for.
    /// </summary>
    internal static class PasswordVault
    {
        private const string EntropyPrefix = "HLUTool.DbPwd|";
        private const uint CRYPTPROTECT_UI_FORBIDDEN = 0x1;

        [StructLayout(LayoutKind.Sequential)]
        private struct DATA_BLOB
        {
            public int cbData;
            public IntPtr pbData;
        }

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptProtectData(ref DATA_BLOB pDataIn, string szDataDescr,
            ref DATA_BLOB pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, uint dwFlags,
            out DATA_BLOB pDataOut);

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptUnprotectData(ref DATA_BLOB pDataIn, IntPtr ppszDataDescr,
            ref DATA_BLOB pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, uint dwFlags,
            out DATA_BLOB pDataOut);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr hMem);

        /// <summary>
        /// Encrypts a password for the given connection key.
        /// </summary>
        /// <param name="password">The plain text password.</param>
        /// <param name="key">The connection key (host, port, database and user).</param>
        /// <returns>A base64 string, or an empty string if protection fails.</returns>
        public static string Protect(string password, string key)
        {
            if (String.IsNullOrEmpty(password))
                return String.Empty;

            try
            {
                byte[] result = Transform(Encoding.UTF8.GetBytes(password),
                    Encoding.UTF8.GetBytes(EntropyPrefix + key), true);
                return result == null ? String.Empty : Convert.ToBase64String(result);
            }
            catch (Exception)
            {
                return String.Empty;
            }
        }

        /// <summary>
        /// Decrypts a stored password for the given connection key.
        /// </summary>
        /// <param name="stored">The stored base64 string.</param>
        /// <param name="key">The connection key (host, port, database and user).</param>
        /// <returns>The plain text password, or null if it can't be decrypted.</returns>
        public static string Unprotect(string stored, string key)
        {
            if (String.IsNullOrEmpty(stored))
                return null;

            try
            {
                byte[] result = Transform(Convert.FromBase64String(stored),
                    Encoding.UTF8.GetBytes(EntropyPrefix + key), false);
                return result == null ? null : Encoding.UTF8.GetString(result);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static byte[] Transform(byte[] input, byte[] entropy, bool protect)
        {
            DATA_BLOB inBlob = default, entBlob = default, outBlob = default;
            try
            {
                inBlob.cbData = input.Length;
                inBlob.pbData = Marshal.AllocHGlobal(input.Length);
                Marshal.Copy(input, 0, inBlob.pbData, input.Length);

                entBlob.cbData = entropy.Length;
                entBlob.pbData = Marshal.AllocHGlobal(entropy.Length);
                Marshal.Copy(entropy, 0, entBlob.pbData, entropy.Length);

                bool ok = protect
                    ? CryptProtectData(ref inBlob, null, ref entBlob, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out outBlob)
                    : CryptUnprotectData(ref inBlob, IntPtr.Zero, ref entBlob, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out outBlob);

                if (!ok)
                    return null;

                byte[] output = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, output, 0, outBlob.cbData);
                return output;
            }
            finally
            {
                if (inBlob.pbData != IntPtr.Zero)
                    Marshal.FreeHGlobal(inBlob.pbData);
                if (entBlob.pbData != IntPtr.Zero)
                    Marshal.FreeHGlobal(entBlob.pbData);
                if (outBlob.pbData != IntPtr.Zero)
                    LocalFree(outBlob.pbData);
            }
        }
    }
}