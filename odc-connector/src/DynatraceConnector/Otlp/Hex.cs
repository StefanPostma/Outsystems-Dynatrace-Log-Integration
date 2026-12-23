using Google.Protobuf;

namespace OutSystemsDynatrace.Connector.Otlp
{
    internal static class Hex
    {
        /// <summary>Parses a hex id of exactly <paramref name="byteLength"/> bytes. All-zero ids are invalid.</summary>
        public static bool TryParseId(string? text, int byteLength, out ByteString id)
        {
            id = ByteString.Empty;
            if (string.IsNullOrWhiteSpace(text)) return false;
            var s = text.Trim();
            if (s.Length != byteLength * 2) return false;
            var bytes = new byte[byteLength];
            var any = false;
            for (var i = 0; i < byteLength; i++)
            {
                var hi = Nibble(s[i * 2]);
                var lo = Nibble(s[i * 2 + 1]);
                if (hi < 0 || lo < 0) return false;
                bytes[i] = (byte)((hi << 4) | lo);
                if (bytes[i] != 0) any = true;
            }
            if (!any) return false;
            id = ByteString.CopyFrom(bytes);
            return true;
        }

        public static string ToHex(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();

        private static int Nibble(char c) => c switch
        {
            >= '0' and <= '9' => c - '0',
            >= 'a' and <= 'f' => c - 'a' + 10,
            >= 'A' and <= 'F' => c - 'A' + 10,
            _ => -1,
        };
    }
}
