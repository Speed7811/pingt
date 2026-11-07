using System.Text.RegularExpressions;

namespace pingt
{
  internal class IPAddress
  {

    public static bool TryParseStrict(string strIP, ref System.Net.IPAddress objIPAddress)
    {

      if (strIP.Contains(":"))
      {
        return System.Net.IPAddress.TryParse(strIP, out objIPAddress); // IPv6
      }
      else
      {

        string strPattern = @"^(25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)\." +
                            @"(25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)\." +
                            @"(25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)\." +
                            @"(25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)$";

        if (Regex.IsMatch(strIP, strPattern)) // Check formar
        {
          return System.Net.IPAddress.TryParse(strIP, out objIPAddress); // Default parsing
        }
        else
        {
          return false;
        }

      }

    }

  }
}
