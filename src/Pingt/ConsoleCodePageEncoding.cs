using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace Pingt
{
    internal sealed partial class ConsoleCodePageEncoding : Encoding
    {
        private readonly uint _codePage;

        private ConsoleCodePageEncoding(uint codePage)
            : base((int)codePage)
        {
            _codePage = codePage;
        }

        public static Encoding Create()
        {
            uint codePage = GetConsoleOutputCP();

            if (codePage == 0)
            {
                return new UTF8Encoding(false);
            }

            return new ConsoleCodePageEncoding(codePage);
        }

        public override int GetByteCount(char[] chars, int index, int count)
        {
            return Encode(chars.AsSpan(index, count), Span<byte>.Empty);
        }

        public override int GetBytes(char[] chars, int charIndex, int charCount, byte[] bytes, int byteIndex)
        {
            return Encode(chars.AsSpan(charIndex, charCount), bytes.AsSpan(byteIndex));
        }

        public override int GetCharCount(byte[] bytes, int index, int count)
        {
            return Decode(bytes.AsSpan(index, count), Span<char>.Empty);
        }

        public override int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex)
        {
            return Decode(bytes.AsSpan(byteIndex, byteCount), chars.AsSpan(charIndex));
        }

        public override int GetMaxByteCount(int charCount)
        {
            return (charCount + 1) * 4;
        }

        public override int GetMaxCharCount(int byteCount)
        {
            return byteCount + 1;
        }

        private unsafe int Encode(ReadOnlySpan<char> chars, Span<byte> bytes)
        {
            if (chars.IsEmpty)
            {
                return 0;
            }

            fixed (char* charPointer = chars)
            fixed (byte* bytePointer = bytes)
            {
                int byteCount = WideCharToMultiByte(_codePage, 0, charPointer, chars.Length, bytePointer, bytes.Length, null, null);

                if (byteCount == 0)
                {
                    throw new Win32Exception(Marshal.GetLastPInvokeError());
                }

                return byteCount;
            }
        }

        private unsafe int Decode(ReadOnlySpan<byte> bytes, Span<char> chars)
        {
            if (bytes.IsEmpty)
            {
                return 0;
            }

            fixed (byte* bytePointer = bytes)
            fixed (char* charPointer = chars)
            {
                int charCount = MultiByteToWideChar(_codePage, 0, bytePointer, bytes.Length, charPointer, chars.Length);

                if (charCount == 0)
                {
                    throw new Win32Exception(Marshal.GetLastPInvokeError());
                }

                return charCount;
            }
        }

        [LibraryImport("kernel32.dll")]
        private static partial uint GetConsoleOutputCP();

        [LibraryImport("kernel32.dll", SetLastError = true)]
        private static unsafe partial int WideCharToMultiByte(uint codePage, uint dwFlags, char* lpWideCharStr, int cchWideChar, byte* lpMultiByteStr, int cbMultiByte, byte* lpDefaultChar, int* lpUsedDefaultChar);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        private static unsafe partial int MultiByteToWideChar(uint codePage, uint dwFlags, byte* lpMultiByteStr, int cbMultiByte, char* lpWideCharStr, int cchWideChar);
    }
}
