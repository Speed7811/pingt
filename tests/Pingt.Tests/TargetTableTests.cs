using Xunit;

namespace Pingt.Tests
{
    [UseCulture("de-DE")]
    public class TargetTableTests
    {
        private const int Width = 119;
        private const int WideWidth = 130;
        private const int Height = 29;

        private static readonly DateTime s_startTime = new DateTime(2026, 12, 19, 13, 0, 0, DateTimeKind.Utc);
        private static readonly DateTime s_now = s_startTime.AddSeconds(761);

        [Fact]
        public void ShowsOneRowPerTarget()
        {
            Assert.Equal(new[]
            {
                "",
                "Läuft seit 00:12:41 - 2 OK, 1 ausgefallen, 1 nicht erreichbar",
                "",
                "Ziel                     Status             Zeit   Min.   Max.    Mittel    Median    95%    Jitter             Verloren  Ausfälle",
                "――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――",
                "router [192.168.1.1]     OK                  2ms    2ms    2ms       2ms       2ms    2ms       n/a             0/1 (0%)         0",
                "server01 [192.168.1.21]  OK                  4ms    2ms    4ms       3ms       3ms    4ms       2ms         1/3 (33,33%)         1",
                "server02 [192.168.1.22]  Ausfall 00:00:14      -    2ms    2ms       2ms       2ms    2ms       n/a         1/2 (50,00%)         1",
                "drucker [192.168.1.50]   Nicht erreichbar      -    n/a    n/a       n/a       n/a    n/a       n/a        1/1 (100,00%)         1",
                "――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――――"
            }, GetTexts(GetTargets(), WideWidth, Height));
        }

        [Fact]
        public void ShowsReachableFailedAndUnreachableTargetsInTheTitle()
        {
            List<PingTargetSnapshot> targets = GetTargets().Select(target => target.GetSnapshot()).ToList();

            Assert.Equal("Pingt - 2/1/1 - 00:12:41", Program.TargetTable.GetTitleText(targets, s_now.Subtract(s_startTime)));
            Assert.Equal("Pingt - 2/0/0 - 00:12:41", Program.TargetTable.GetTitleText(targets.Take(2).ToList(), s_now.Subtract(s_startTime)));
        }

        [Fact]
        public void ColorsRowsByState()
        {
            List<ConsoleLine> lines = GetLines(GetTargets(), Width, Height);

            Assert.Equal(new ConsoleColor?[] { ConsoleColor.Green, ConsoleColor.Green, ConsoleColor.Yellow, ConsoleColor.Red }, lines.Skip(5).Take(4).Select(line => line.Color));
        }

        [Fact]
        public void MarksSlowTargets()
        {
            PingTarget target = CreateTarget("router", "192.168.1.1", 100);
            target.AddReply(148, s_startTime);

            ConsoleLine line = GetLines(new[] { target }, Width, Height)[5];

            Assert.Matches("^router \\[192\\.168\\.1\\.1\\]  Langsam           148ms  148ms  148ms     148ms             0/1 \\(0%\\)  1 \\(100,00%\\)         0$", line.Text);
            Assert.Equal(ConsoleColor.Cyan, line.Color);
        }

        [Fact]
        public void KeepsTheLayoutWhenTheStateChanges()
        {
            var table = new Program.TargetTable();
            var target = new PingTarget("router", s_startTime, 100);

            string header = GetHeader(table, target, s_startTime);

            target.SetAddress("router", "192.168.178.250");
            Assert.Equal(header, GetHeader(table, target, s_startTime));

            target.AddReply(3, s_startTime.AddSeconds(1));
            Assert.Equal(header, GetHeader(table, target, s_startTime.AddSeconds(1)));

            target.AddReply(148, s_startTime.AddSeconds(2));
            Assert.Equal(header, GetHeader(table, target, s_startTime.AddSeconds(2)));

            target.AddLoss("Zeitüberschreitung", s_startTime.AddSeconds(6), s_startTime.AddSeconds(6));
            Assert.Equal(header, GetHeader(table, target, s_startTime.AddHours(23)));

            target.SetHostNotFound(s_startTime.AddSeconds(7));
            Assert.Equal(header, GetHeader(table, target, s_startTime.AddSeconds(7)));
        }

        [Fact]
        public void NeverShrinksAWidenedColumn()
        {
            var table = new Program.TargetTable();
            PingTarget target = CreateTarget("router", "192.168.1.1");
            target.AddReply(1, s_startTime);
            string firstHeader = GetHeader(table, target, s_startTime);

            target.AddLoss("Zeitüberschreitung", s_startTime.AddSeconds(5), s_startTime.AddSeconds(5));
            string widenedHeader = GetHeader(table, target, s_startTime.AddDays(3));
            Assert.True(widenedHeader.Length > firstHeader.Length);

            target.AddReply(1, s_startTime.AddDays(3));
            Assert.Equal(widenedHeader, GetHeader(table, target, s_startTime.AddDays(3)));
            Assert.Equal(widenedHeader, table.GetTableLines(new[] { target.GetSnapshot() }, s_startTime.AddDays(3))[0].Text);
        }

        [Theory]
        [InlineData(60)]
        [InlineData(90)]
        [InlineData(119)]
        [InlineData(160)]
        public void ShowsTheSameColumnsAtTheEnd(int width)
        {
            var table = new Program.TargetTable();
            List<PingTargetSnapshot> targets = GetTargets().Select(target => target.GetSnapshot()).ToList();

            string header = table.GetScreenLines(targets, s_startTime, s_now, width, Height)[3].Text;

            Assert.Equal(header, table.GetTableLines(targets, s_now)[0].Text);
        }

        [Fact]
        public void FitsIntoTheWindowAtTheEndWithFullNames()
        {
            var table = new Program.TargetTable();
            PingTargetSnapshot[] targets = { CreateTarget("sql-cluster-node02.department.company.local", "192.168.1.1").GetSnapshot() };

            table.GetScreenLines(targets, s_startTime, s_now, Width, Height);

            List<ConsoleLine> lines = table.GetTableLines(targets, s_now);
            Assert.StartsWith("sql-cluster-node02.department.company.local  ", lines[2].Text);
            Assert.All(lines, line => Assert.True(line.Text.Length <= Width));
        }

        [Fact]
        public void FitsTheLongestIPv6AddressIntoANormalWindow()
        {
            const string Address = "2001:1db8:1234:5678:9abc:def0:1234:5678";
            PingTarget target = CreateTarget(Address, Address);

            List<string> texts = GetTexts(new[] { target }, Width, Height);

            Assert.Equal(Width, texts[3].Length);
            Assert.Contains("Min.", texts[3]);
            Assert.StartsWith(Address, texts[5]);
        }

        [Fact]
        public void ShowsTheAddressOnlyWhenItDiffersFromTheName()
        {
            PingTarget[] targets = { CreateTarget("www.google.de", "142.250.185.99"), CreateTarget("8.8.8.8", "8.8.8.8"), new PingTarget("server99", s_startTime) };

            List<string> texts = GetTexts(targets, Width, Height);

            Assert.StartsWith("www.google.de [142.250.185.99]  ", texts[5]);
            Assert.StartsWith("8.8.8.8   ", texts[6]);
            Assert.StartsWith("server99   ", texts[7]);
        }

        [Fact]
        public void HidesTheAddressBeforeTheMinimumInANarrowWindow()
        {
            PingTarget[] targets = { CreateTarget("www.google.de", "142.250.185.99"), CreateTarget("8.8.8.8", "8.8.8.8") };

            List<string> texts = GetTexts(targets, 95, Height);

            Assert.StartsWith("www.google.de  ", texts[5]);
            Assert.StartsWith("8.8.8.8        ", texts[6]);
            Assert.Contains("Min.", texts[3]);
        }

        [Theory]
        [InlineData(120, "Ziel                     Status             Zeit   Min.   Max.    Mittel    95%    Jitter             Verloren  Ausfälle")]
        [InlineData(129, "Ziel                     Status             Zeit   Min.   Max.    Mittel    95%    Jitter             Verloren  Ausfälle")]
        [InlineData(110, "Ziel                     Status             Zeit   Min.   Max.    Mittel    95%             Verloren  Ausfälle")]
        [InlineData(119, "Ziel                     Status             Zeit   Min.   Max.    Mittel    95%             Verloren  Ausfälle")]
        [InlineData(103, "Ziel                     Status             Zeit   Min.   Max.    Mittel             Verloren  Ausfälle")]
        [InlineData(109, "Ziel                     Status             Zeit   Min.   Max.    Mittel             Verloren  Ausfälle")]
        [InlineData(88, "Ziel      Status             Zeit   Min.   Max.    Mittel             Verloren  Ausfälle")]
        [InlineData(74, "Ziel      Status             Zeit    Mittel             Verloren  Ausfälle")]
        [InlineData(54, "Ziel      Status             Zeit             Verloren")]
        public void HidesColumnsInANarrowWindow(int width, string expectedHeader)
        {
            List<string> texts = GetTexts(GetTargets(), width, Height);

            Assert.Equal(expectedHeader, texts[3]);
            Assert.All(texts, text => Assert.True(text.Length <= width));
        }

        [Fact]
        public void ShowsOutagesFirstAndUnreachableTargetsLastWhenNotEveryTargetFits()
        {
            PingTarget[] targets = GetTargets().Reverse().ToArray();

            Assert.Equal(new[] { "drucker", "server02", "server01", "router" }, GetFirstWords(GetTexts(targets, Width, 10).Skip(5).Take(4)));

            List<string> texts = GetTexts(targets, Width, 9);
            Assert.Equal(9, texts.Count);
            Assert.Equal(new[] { "server02", "server01" }, GetFirstWords(texts.Skip(5).Take(2)));
            Assert.Equal("+ 2 weitere", texts[7]);
        }

        [Fact]
        public void ScrollsWithTheKeyboard()
        {
            const int LowHeight = 10;
            var table = new Program.TargetTable { AcceptsKeys = true };
            List<PingTargetSnapshot> targets = Enumerable.Range(1, 10).Select(index => CreateTarget($"host{index:00}", $"192.168.1.{index}").GetSnapshot()).ToList();
            List<string> GetScreenTexts(int height = LowHeight) => table.GetScreenLines(targets, s_startTime, s_now, Width, height).Select(line => line.Text).ToList();

            void AssertPosition(int first, int last)
            {
                List<string> texts = GetScreenTexts();
                Assert.Equal(LowHeight, texts.Count);
                Assert.Equal(Enumerable.Range(first, last - first + 1).Select(index => $"host{index:00}"), GetFirstWords(texts.Skip(5).Take(3)));
                Assert.Equal($"Ziele {first}-{last} von 10 (Pfeiltasten, Bild auf/ab)", texts[8]);
            }

            AssertPosition(1, 3);

            foreach ((ConsoleKey key, int first) in new[]
            {
                (ConsoleKey.UpArrow, 1), (ConsoleKey.DownArrow, 2), (ConsoleKey.PageDown, 5), (ConsoleKey.PageDown, 8), (ConsoleKey.PageDown, 8), (ConsoleKey.DownArrow, 8),
                (ConsoleKey.UpArrow, 7), (ConsoleKey.PageUp, 4), (ConsoleKey.Home, 1), (ConsoleKey.End, 8), (ConsoleKey.X, 8)
            })
            {
                table.HandleKey(key);
                AssertPosition(first, first + 2);
            }

            Assert.Equal(new[] { "host01", "host10" }, GetFirstWords(new[] { GetScreenTexts(Height)[5], GetScreenTexts(Height)[14] }));
            AssertPosition(1, 3);
        }

        private static IEnumerable<string> GetFirstWords(IEnumerable<string> texts)
        {
            return texts.Select(text => text.Split(' ')[0]);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(5)]
        [InlineData(12)]
        public void NeverExceedsTheWindow(int height)
        {
            Assert.True(GetLines(GetTargets(), 20, height).Count <= height);
            Assert.All(GetLines(GetTargets(), 20, height), line => Assert.True(line.Text.Length <= 20));
        }

        [Fact]
        public void ShortensLongHostNamesOnlyOnTheScreen()
        {
            PingTarget[] targets =
            {
                CreateTarget("sql-cluster-node02.company.local", "192.168.1.1"),
                CreateTarget("a-very-long-host-name-without-a-domain", "192.168.1.2"),
                CreateTarget("2001:db8:1234:5678:9abc:def0:1234:5678", "2001:db8:1234:5678:9abc:def0:1234:5678")
            };

            List<string> texts = GetTexts(targets, 200, Height);
            Assert.StartsWith("sql-cluster-node02 [192.168.1.1]  ", texts[5]);
            Assert.StartsWith("a-very-long-host-name-wi [192.168.1.2]  ", texts[6]);
            Assert.StartsWith("2001:db8:1234:5678:9abc:def0:1234:5678  ", texts[7]);

            Assert.StartsWith("sql-cluster-node02.company.local [192.168.1.1]  ", new Program.TargetTable().GetTableLines(targets.Select(target => target.GetSnapshot()).ToList(), s_now)[2].Text);
        }

        [Fact]
        public void DescribesStatusChanges()
        {
            var target = new PingTarget("server01", s_startTime);

            Assert.EndsWith("] server01: Nicht erreichbar - Zeitüberschreitung", GetText(target.AddLoss("Zeitüberschreitung", s_startTime.AddSeconds(4), s_startTime.AddSeconds(4))));
            Assert.EndsWith("] server01: Erreichbar nach 00:00:10.000, 1 verloren", GetText(target.AddReply(1, s_startTime.AddSeconds(10))));
            Assert.EndsWith("] server01: Ausfall - Zeitüberschreitung", GetText(target.AddLoss("Zeitüberschreitung", s_startTime.AddSeconds(15), s_startTime.AddSeconds(15))));
            Assert.EndsWith("] server01: Wieder erreichbar nach 00:00:02.500, 1 verloren", GetText(target.AddReply(1, s_startTime.AddSeconds(17.5))));
        }

        [Fact]
        public void ListsTheOutagesInTheOrderOfTheTable()
        {
            PingTarget server02 = CreateTarget("server02", "192.168.1.22");
            server02.AddReply(1, s_startTime);
            server02.AddLoss("Zeitüberschreitung", s_startTime.AddSeconds(20), s_startTime.AddSeconds(20));
            server02.AddReply(1, s_startTime.AddSeconds(42.03));
            server02.AddLoss("Zeitüberschreitung", s_startTime.AddSeconds(60), s_startTime.AddSeconds(60));
            server02.AddReply(1, s_startTime.AddSeconds(61));

            PingTarget printer = CreateTarget("drucker", "192.168.1.50");
            printer.AddLoss("Zeitüberschreitung", s_startTime.AddSeconds(4), s_startTime.AddSeconds(4));

            PingTarget router = CreateTarget("router", "192.168.1.1");
            router.AddReply(1, s_startTime);

            PingTarget server01 = CreateTarget("server01", "192.168.1.21");
            server01.AddReply(1, s_startTime);
            server01.AddLoss("Zeitüberschreitung", s_startTime.AddSeconds(5), s_startTime.AddSeconds(5));
            server01.AddReply(1, s_startTime.AddSeconds(7));

            List<ConsoleLine> lines = Program.TargetTable.GetOutageLines(new[] { server02, printer, router, server01 }, 0, s_startTime, s_now);

            Assert.Equal(7, lines.Count);
            Assert.Matches(@"^server02  \S+  \S+  00:00:22\.030         1$", lines[2].Text);
            Assert.Matches(@"^server02  \S+  \S+  00:00:01\.000         1$", lines[3].Text);
            Assert.Matches(@"^drucker   \S+  -             00:12:41\.000         1$", lines[4].Text);
            Assert.Matches(@"^server01  \S+  \S+  00:00:02\.000         1$", lines[5].Text);
            Assert.Equal(new ConsoleColor?[] { ConsoleColor.Yellow, ConsoleColor.Yellow, ConsoleColor.Red, ConsoleColor.Yellow }, lines.Skip(2).Take(4).Select(line => line.Color));
        }

        [Fact]
        public void HidesUnreachableTargetsOnRequest()
        {
            var table = new Program.TargetTable { AcceptsKeys = true };
            List<PingTargetSnapshot> targets = GetTargets().Append(CreateUnknownHost()).Select(target => target.GetSnapshot()).ToList();
            List<string> GetScreenTexts(int height = Height) => table.GetScreenLines(targets, s_startTime, s_now, WideWidth, height).Select(line => line.Text).ToList();

            List<string> texts = GetScreenTexts();
            Assert.Equal(11, texts.Count);
            Assert.EndsWith("  H: Ausblenden", texts[1]);
            Assert.Equal(texts[3].Length, texts[1].Length);

            table.HandleKey(ConsoleKey.H);
            List<string> remainingTexts = GetScreenTexts();
            Assert.Equal(10, remainingTexts.Count);
            Assert.Contains("2 OK, 1 ausgefallen, 2 nicht erreichbar", remainingTexts[1]);
            Assert.EndsWith("  H: Einblenden", remainingTexts[1]);
            Assert.Equal(texts.Skip(3).Take(5), remainingTexts.Skip(3).Take(5));
            Assert.Equal("+ 2 nicht erreichbar (ausgeblendet)", remainingTexts[8]);
            Assert.Equal(remainingTexts.Skip(3), table.GetTableLines(targets, s_now).Select(line => line.Text));

            List<string> lowWindowTexts = GetScreenTexts(9);
            Assert.Equal(9, lowWindowTexts.Count);
            Assert.Contains("server02", lowWindowTexts[5]);
            Assert.Equal("Ziele 1-1 von 3 (Pfeiltasten, Bild auf/ab)", lowWindowTexts[6]);
            Assert.Equal("+ 2 nicht erreichbar (ausgeblendet)", lowWindowTexts[7]);

            table.HandleKey(ConsoleKey.H);
            Assert.Equal(texts, GetScreenTexts());
        }

        [Fact]
        public void ShowsAHiddenTargetAfterItsFirstReply()
        {
            var table = new Program.TargetTable { AcceptsKeys = true };
            PingTarget router = CreateTarget("router", "192.168.1.1");
            PingTarget printer = CreateTarget("drucker", "192.168.1.50");
            router.AddReply(1, s_startTime);
            printer.AddLoss("Zeitüberschreitung", s_startTime.AddSeconds(4), s_startTime.AddSeconds(4));
            table.HandleKey(ConsoleKey.H);

            List<string> GetRows() => table.GetScreenLines(new[] { printer.GetSnapshot(), router.GetSnapshot() }, s_startTime, s_now, Width, Height).Skip(5).Select(line => line.Text.Split(' ')[0]).ToList();

            Assert.Equal(new[] { "router", "+" }, GetRows().Take(2));

            printer.AddReply(1, s_startTime.AddSeconds(10));
            Assert.Equal(new[] { "drucker", "router" }, GetRows().Take(2));
            Assert.Equal(3, GetRows().Count);

            printer.AddLoss("Zeitüberschreitung", s_startTime.AddSeconds(20), s_startTime.AddSeconds(20));
            Assert.Equal(new[] { "drucker", "router" }, GetRows().Take(2));
        }

        [Fact]
        public void OffersHidingOnlyWithUnreachableTargetsAndAKeyboard()
        {
            PingTargetSnapshot[] reachableTargets = GetTargets().Take(2).Select(target => target.GetSnapshot()).ToArray();
            PingTargetSnapshot[] allTargets = GetTargets().Select(target => target.GetSnapshot()).ToArray();

            string GetStatusLine(bool acceptsKeys, PingTargetSnapshot[] targets, int width = WideWidth) => new Program.TargetTable { AcceptsKeys = acceptsKeys }.GetScreenLines(targets, s_startTime, s_now, width, Height)[1].Text;

            Assert.Equal("Läuft seit 00:12:41 - 2 OK, 0 ausgefallen, 0 nicht erreichbar", GetStatusLine(true, reachableTargets));
            Assert.DoesNotContain("H: ", GetStatusLine(false, allTargets));
            Assert.EndsWith("H: Ausblenden", GetStatusLine(true, allTargets, 90));
            Assert.EndsWith("1 nicht erreichbar", GetStatusLine(true, allTargets, 70));
        }

        [Fact]
        public void CountsHiddenTargetsInTheListOfOutages()
        {
            List<ConsoleLine> lines = Program.TargetTable.GetOutageLines(GetTargets().Take(3), 1, s_startTime, s_now);

            Assert.Equal(6, lines.Count);
            Assert.Equal("+ 1 nicht erreichbar (ausgeblendet)", lines[4].Text);
        }

        private static PingTarget CreateUnknownHost()
        {
            var target = new PingTarget("server99", s_startTime);
            target.SetHostNotFound(s_startTime);

            return target;
        }

        private static string GetHeader(Program.TargetTable table, PingTarget target, DateTime now)
        {
            return table.GetScreenLines(new[] { target.GetSnapshot() }, s_startTime, now, Width, Height)[3].Text;
        }

        private static string GetText(StatusChange statusChange)
        {
            return Program.TargetTable.GetStatusChangeLine(statusChange).Text;
        }

        private static List<string> GetTexts(IEnumerable<PingTarget> targets, int width, int height)
        {
            return GetLines(targets, width, height).Select(line => line.Text).ToList();
        }

        private static List<ConsoleLine> GetLines(IEnumerable<PingTarget> targets, int width, int height)
        {
            return new Program.TargetTable().GetScreenLines(targets.Select(target => target.GetSnapshot()).ToList(), s_startTime, s_now, width, height);
        }

        private static PingTarget[] GetTargets()
        {
            PingTarget router = CreateTarget("router", "192.168.1.1");
            router.AddReply(2, s_startTime);

            PingTarget server01 = CreateTarget("server01", "192.168.1.21");
            server01.AddReply(2, s_startTime);
            server01.AddLoss("Request timed out", s_startTime.AddSeconds(5), s_startTime.AddSeconds(5));
            server01.AddReply(4, s_startTime.AddSeconds(7));

            PingTarget server02 = CreateTarget("server02", "192.168.1.22");
            server02.AddReply(2, s_startTime);
            server02.AddLoss("Request timed out", s_now.AddSeconds(-14), s_now.AddSeconds(-14));

            PingTarget printer = CreateTarget("drucker", "192.168.1.50");
            printer.AddLoss("Request timed out", s_startTime.AddSeconds(4), s_startTime.AddSeconds(4));

            return new[] { router, server01, server02, printer };
        }

        private static PingTarget CreateTarget(string name, string address, int? slowThreshold = null)
        {
            var target = new PingTarget(name, s_startTime, slowThreshold);
            target.SetAddress(name, address);

            return target;
        }
    }
}
