using System.Text.RegularExpressions;

namespace Pingt
{
    internal class IPAddressParser
    {
        public static bool TryParseStrict(string ip, ref System.Net.IPAddress ipAddress)
        {
            if (ip.Contains(":"))
            {
                return System.Net.IPAddress.TryParse(ip, out ipAddress); // IPv6
            }
            else
            {
                string pattern = @"^(25[0-5]|2[0-4][0-9]|1[0-9][0-9]|[1-9]?[0-9])\." +
                                    @"(25[0-5]|2[0-4][0-9]|1[0-9][0-9]|[1-9]?[0-9])\." +
                                    @"(25[0-5]|2[0-4][0-9]|1[0-9][0-9]|[1-9]?[0-9])\." +
                                    @"(25[0-5]|2[0-4][0-9]|1[0-9][0-9]|[1-9]?[0-9])$";

                if (Regex.IsMatch(ip, pattern)) // Check formar
                {
                    return System.Net.IPAddress.TryParse(ip, out ipAddress); // Default parsing
                }
                else
                {
                    return false;
                }
            }
        }
    }
}
