using System;
using System.Collections.Generic;
using System.Linq;
using Pingt.Resources;

namespace Pingt
{
    internal static partial class Program
    {
        internal sealed class TargetTable
        {
            private const int MaxNameLength = 24;
            private const int FixedLineCount = 6;
            private const int KeyHintDistance = 4;

            private const string TargetWithAddress = "TargetWithAddress";

            private const int AddressWidth = 15;
            private const int RoundTripTimeWidth = 5;
            private const int AverageWidth = 8;
            private const int LostWidth = 19;
            private const int SlowWidth = 11;

            private static readonly Func<string>[] s_columnsToHide =
            {
                () => Strings.ColumnRttMedian,
                () => Strings.ColumnRttJitter,
                () => Strings.ColumnRttPercentile95,
                () => TargetWithAddress,
                () => Strings.ColumnRttMin,
                () => Strings.ColumnRttMax,
                () => Strings.ColumnRttAverage,
                () => Strings.ColumnOutages,
                () => Strings.ColumnSlow
            };

            private readonly Dictionary<string, int> _columnWidths = new Dictionary<string, int>();
            private readonly HashSet<string> _hiddenColumns = new HashSet<string>();
            private int _width = int.MaxValue;
            private bool _hidesUnreachableTargets;
            private int _firstRowIndex;
            private int _maxFirstRowIndex;
            private int _pageRowCount;

            public bool AcceptsKeys { get; init; }

            public void HandleKey(ConsoleKey key)
            {
                switch (key)
                {
                    case ToggleUnreachableTargetsKey:
                        _hidesUnreachableTargets = !_hidesUnreachableTargets;
                        ScrollTo(0);
                        break;
                    case ConsoleKey.UpArrow:
                        ScrollTo(_firstRowIndex - 1);
                        break;
                    case ConsoleKey.DownArrow:
                        ScrollTo(_firstRowIndex + 1);
                        break;
                    case ConsoleKey.PageUp:
                        ScrollTo(_firstRowIndex - _pageRowCount);
                        break;
                    case ConsoleKey.PageDown:
                        ScrollTo(_firstRowIndex + _pageRowCount);
                        break;
                    case ConsoleKey.Home:
                        ScrollTo(0);
                        break;
                    case ConsoleKey.End:
                        ScrollTo(_maxFirstRowIndex);
                        break;
                }
            }

            private void ScrollTo(int rowIndex)
            {
                _firstRowIndex = Math.Clamp(rowIndex, 0, _maxFirstRowIndex);
            }

            public bool IsHidden(PingTargetSnapshot target)
            {
                return _hidesUnreachableTargets && IsUnreachable(target);
            }

            public List<ConsoleLine> GetScreenLines(IReadOnlyList<PingTargetSnapshot> targets, DateTime startTime, DateTime now, int width, int height)
            {
                List<PingTargetSnapshot> visibleTargets = targets.Where(target => !IsHidden(target)).ToList();
                int hiddenCount = targets.Count - visibleTargets.Count;
                int targetCount = visibleTargets.Count;
                int maxRowCount = Math.Max(height - FixedLineCount - (hiddenCount > 0 ? 1 : 0), 1);
                bool isScrollable = targetCount > maxRowCount;

                _pageRowCount = isScrollable ? Math.Max(maxRowCount - 1, 1) : targetCount;
                _maxFirstRowIndex = targetCount - _pageRowCount;
                ScrollTo(_firstRowIndex);

                if (isScrollable)
                {
                    visibleTargets = visibleTargets.OrderBy(GetSortRank).Skip(_firstRowIndex).Take(_pageRowCount).ToList();
                }

                if (width != _width)
                {
                    _columnWidths.Clear();
                    _hiddenColumns.Clear();
                    _width = width;
                }

                ExtendColumnWidths(targets, now);
                HideColumns(GetColumnNames(targets).ToList(), _columnWidths, _hiddenColumns);

                List<ConsoleLine> tableLines = GetTableLines(GetColumnNames(targets), visibleTargets, now, true, _columnWidths, _hiddenColumns);

                if (isScrollable)
                {
                    string positionText = AcceptsKeys
                        ? string.Format(Strings.ScrollPosition, _firstRowIndex + 1, _firstRowIndex + _pageRowCount, targetCount)
                        : string.Format(Strings.MoreTargets, targetCount - _pageRowCount);

                    tableLines.Insert(tableLines.Count - 1, new ConsoleLine(positionText, null));
                }

                InsertHiddenTargetsLine(tableLines, hiddenCount);

                var lines = new List<ConsoleLine>();
                lines.Add(new ConsoleLine(string.Empty, null));
                lines.Add(new ConsoleLine(GetHeaderText(targets, now.Subtract(startTime), tableLines[0].Text.Length, width), null));
                lines.Add(new ConsoleLine(string.Empty, null));
                lines.AddRange(tableLines);

                return lines.Take(height).Select(line => line with { Text = line.Text.Substring(0, Math.Min(line.Text.Length, width)) }).ToList();
            }

            public List<ConsoleLine> GetTableLines(IReadOnlyList<PingTargetSnapshot> targets, DateTime now)
            {
                ExtendColumnWidths(targets, now);

                var columnWidths = new Dictionary<string, int>(_columnWidths);
                columnWidths[Strings.ColumnTarget] = Math.Max(columnWidths[Strings.ColumnTarget], targets.Max(target => GetTargetText(target, false, false).Length));
                columnWidths[TargetWithAddress] = Math.Max(columnWidths[TargetWithAddress], targets.Max(target => GetTargetText(target, false, true).Length));

                var hiddenColumns = new HashSet<string>(_hiddenColumns);
                HideColumns(GetColumnNames(targets).ToList(), columnWidths, hiddenColumns);

                List<PingTargetSnapshot> visibleTargets = targets.Where(target => !IsHidden(target)).ToList();
                List<ConsoleLine> lines = GetTableLines(GetColumnNames(targets), visibleTargets, now, false, columnWidths, hiddenColumns);

                InsertHiddenTargetsLine(lines, targets.Count - visibleTargets.Count);

                return lines;
            }

            public static string GetHiddenTargetsText(int hiddenCount)
            {
                return string.Format(Strings.HiddenTargets, hiddenCount);
            }

            private static void InsertHiddenTargetsLine(List<ConsoleLine> lines, int hiddenCount)
            {
                if (hiddenCount > 0)
                {
                    lines.Insert(lines.Count - 1, new ConsoleLine(GetHiddenTargetsText(hiddenCount), null));
                }
            }

            public static List<ConsoleLine> GetOutageLines(IEnumerable<PingTarget> targets, int hiddenCount, DateTime startTime, DateTime now)
            {
                string dateTimeFormat = GetDateTimePattern(now.ToLocalTime().Date != startTime.ToLocalTime().Date);

                var grid = new ConsoleGrid(new[]
                {
                    new ConsoleGrid.Column(Strings.ColumnTarget, ConsoleGrid.TextAlignment.Left),
                    new ConsoleGrid.Column(Strings.ColumnStart, ConsoleGrid.TextAlignment.Left),
                    new ConsoleGrid.Column(Strings.ColumnFinish, ConsoleGrid.TextAlignment.Left),
                    new ConsoleGrid.Column(Strings.ColumnDuration, ConsoleGrid.TextAlignment.Left),
                    new ConsoleGrid.Column(Strings.ColumnLost, ConsoleGrid.TextAlignment.Right)
                }, 0);

                grid.AddColumnHeader();
                grid.AddRowLine();

                foreach (Outage outage in targets.SelectMany(target => target.GetOutages()))
                {
                    grid.AddRowValues(new[]
                    {
                        new ConsoleGrid.RowColumnValue(Strings.ColumnTarget, outage.TargetName),
                        new ConsoleGrid.RowColumnValue(Strings.ColumnStart, outage.StartTime.ToLocalTime().ToString(dateTimeFormat)),
                        new ConsoleGrid.RowColumnValue(Strings.ColumnFinish, outage.EndTime.HasValue ? outage.EndTime.Value.ToLocalTime().ToString(dateTimeFormat) : EmptyValue),
                        new ConsoleGrid.RowColumnValue(Strings.ColumnDuration, GetDurationText(outage.EndTime.GetValueOrDefault(now).Subtract(outage.StartTime))),
                        new ConsoleGrid.RowColumnValue(Strings.ColumnLost, outage.LostCount.ToString())
                    }, outage.WasReachedBefore || outage.EndTime.HasValue ? ColorWarn : ColorFailed);
                }

                grid.AddRowLine();

                List<ConsoleLine> lines = grid.GetLines();
                InsertHiddenTargetsLine(lines, hiddenCount);

                return lines;
            }

            public static string GetTitleText(IReadOnlyCollection<PingTargetSnapshot> targets, TimeSpan duration)
            {
                (int reachableCount, int outageCount, int unreachableCount) = CountStates(targets);

                return $"{AppName} - {reachableCount}/{outageCount}/{unreachableCount} - {GetDurationText(duration, false)}";
            }

            private static (int ReachableCount, int OutageCount, int UnreachableCount) CountStates(IReadOnlyCollection<PingTargetSnapshot> targets)
            {
                return (targets.Count(target => target.State == TargetState.Reachable),
                        targets.Count(target => target.State == TargetState.Outage),
                        targets.Count(IsUnreachable));
            }

            private static bool IsUnreachable(PingTargetSnapshot target)
            {
                return target.State is TargetState.Unreachable or TargetState.HostNotFound;
            }

            public static ConsoleLine GetStatusChangeLine(StatusChange statusChange)
            {
                return new ConsoleLine($"[{statusChange.Time.ToLocalTime().ToString(GetDateTimePattern(true))}] {statusChange.TargetName}: {GetStatusChangeText(statusChange)}", GetStateColor(statusChange.State, false));
            }

            private static string GetStatusChangeText(StatusChange statusChange)
            {
                switch (statusChange.State)
                {
                    case TargetState.Outage:
                        return $"{Strings.StatusChangeOutage} - {statusChange.Reason}";
                    case TargetState.Unreachable:
                        return $"{Strings.TargetUnreachable} - {statusChange.Reason}";
                    case TargetState.HostNotFound:
                        return Strings.TargetHostNotFound;
                    case TargetState.Reachable:
                        return string.Format(statusChange.EndedOutage.WasReachedBefore ? Strings.StatusChangeReachableAgain : Strings.StatusChangeReachable,
                                             GetDurationText(statusChange.EndedOutage.EndTime.Value.Subtract(statusChange.EndedOutage.StartTime)),
                                             statusChange.EndedOutage.LostCount);
                    default:
                        throw new ArgumentOutOfRangeException(nameof(statusChange), statusChange.State, null);
                }
            }

            private string GetHeaderText(IReadOnlyCollection<PingTargetSnapshot> targets, TimeSpan duration, int tableWidth, int width)
            {
                (int reachableCount, int outageCount, int unreachableCount) = CountStates(targets);
                string text = string.Format(Strings.TableStatusLine, GetDurationText(duration, false), reachableCount, outageCount, unreachableCount);

                if (!AcceptsKeys || (!_hidesUnreachableTargets && unreachableCount == 0))
                {
                    return text;
                }

                string keyHint = string.Format(_hidesUnreachableTargets ? Strings.KeyHintShow : Strings.KeyHintHide, ToggleUnreachableTargetsKey);
                string textWithKeyHint = text.PadRight(Math.Max(text.Length + KeyHintDistance, tableWidth - keyHint.Length)) + keyHint;

                return textWithKeyHint.Length <= width ? textWithKeyHint : text;
            }

            private static IEnumerable<string> GetColumnNames(IReadOnlyList<PingTargetSnapshot> targets)
            {
                yield return Strings.ColumnTarget;
                yield return Strings.ColumnStatus;
                yield return Strings.ColumnTime;
                yield return Strings.ColumnRttMin;
                yield return Strings.ColumnRttMax;
                yield return Strings.ColumnRttAverage;
                yield return Strings.ColumnRttMedian;
                yield return Strings.ColumnRttPercentile95;
                yield return Strings.ColumnRttJitter;
                yield return Strings.ColumnLost;

                if (targets.Any(target => target.SlowCount.HasValue))
                {
                    yield return Strings.ColumnSlow;
                }

                yield return Strings.ColumnOutages;
            }

            private static Dictionary<string, int> GetReservedColumnWidths()
            {
                string[] stateTexts =
                {
                    Strings.TargetReachable,
                    Strings.TargetSlow,
                    string.Format(Strings.TargetOutage, GetDurationText(TimeSpan.Zero, false)),
                    Strings.TargetUnreachable,
                    Strings.TargetHostNotFound
                };

                return new Dictionary<string, int>
                {
                    { Strings.ColumnStatus, stateTexts.Max(text => text.Length) },
                    { Strings.ColumnTime, RoundTripTimeWidth },
                    { Strings.ColumnRttMin, RoundTripTimeWidth },
                    { Strings.ColumnRttMax, RoundTripTimeWidth },
                    { Strings.ColumnRttAverage, AverageWidth },
                    { Strings.ColumnRttMedian, AverageWidth },
                    { Strings.ColumnRttPercentile95, RoundTripTimeWidth },
                    { Strings.ColumnRttJitter, AverageWidth },
                    { Strings.ColumnLost, LostWidth },
                    { Strings.ColumnSlow, SlowWidth }
                };
            }

            private void ExtendColumnWidths(IReadOnlyList<PingTargetSnapshot> targets, DateTime now)
            {
                if (_columnWidths.Count == 0)
                {
                    foreach (KeyValuePair<string, int> reservedWidth in GetReservedColumnWidths())
                    {
                        ExtendColumnWidth(reservedWidth.Key, reservedWidth.Value);
                    }
                }

                foreach (ConsoleGrid.RowColumnValue value in targets.SelectMany(target => GetRowValues(target, now, true, false)))
                {
                    ExtendColumnWidth(value.ColumnName, Math.Max(value.ColumnName.Length, value.Value.Length));
                }

                ExtendColumnWidth(TargetWithAddress, _columnWidths[Strings.ColumnTarget]);
                ExtendColumnWidth(TargetWithAddress, targets.Max(GetReservedTargetWidth));
            }

            private static int GetReservedTargetWidth(PingTargetSnapshot target)
            {
                bool isAddressPending = target.State == TargetState.Waiting && target.Address == null && !System.Net.IPAddress.TryParse(target.Name, out _);

                return isAddressPending
                    ? GetTargetText(target with { Address = new string(' ', AddressWidth) }, true, true).Length
                    : GetTargetText(target, true, true).Length;
            }

            private void ExtendColumnWidth(string columnName, int width)
            {
                _columnWidths[columnName] = Math.Max(_columnWidths.GetValueOrDefault(columnName), width);
            }

            private void HideColumns(IReadOnlyList<string> columnNames, IReadOnlyDictionary<string, int> columnWidths, HashSet<string> hiddenColumns)
            {
                foreach (Func<string> getColumnName in s_columnsToHide)
                {
                    List<string> visibleColumnNames = columnNames.Where(name => !hiddenColumns.Contains(name)).ToList();

                    if (visibleColumnNames.Sum(name => GetColumnWidth(name, columnWidths, hiddenColumns)) + ConsoleGrid.ColumnWidthDelimiter * (visibleColumnNames.Count - 1) <= _width)
                    {
                        break;
                    }

                    hiddenColumns.Add(getColumnName());
                }
            }

            private static int GetColumnWidth(string columnName, IReadOnlyDictionary<string, int> columnWidths, IReadOnlySet<string> hiddenColumns)
            {
                return columnWidths[columnName == Strings.ColumnTarget && !hiddenColumns.Contains(TargetWithAddress) ? TargetWithAddress : columnName];
            }

            private static List<ConsoleLine> GetTableLines(IEnumerable<string> columnNames, IReadOnlyList<PingTargetSnapshot> targets, DateTime now, bool shortenNames,
                                                           IReadOnlyDictionary<string, int> columnWidths, IReadOnlySet<string> hiddenColumns)
            {
                HashSet<string> visibleColumnNames = columnNames.Where(name => !hiddenColumns.Contains(name)).ToHashSet();
                var grid = new ConsoleGrid(visibleColumnNames.Select(name => new ConsoleGrid.Column(name, GetTextAlignment(name), GetColumnWidth(name, columnWidths, hiddenColumns))), 0);

                grid.AddColumnHeader();
                grid.AddRowLine();

                foreach (PingTargetSnapshot target in targets)
                {
                    grid.AddRowValues(GetRowValues(target, now, shortenNames, !hiddenColumns.Contains(TargetWithAddress)).Where(value => visibleColumnNames.Contains(value.ColumnName)), GetStateColor(target.State, target.IsSlow));
                }

                grid.AddRowLine();

                return grid.GetLines();
            }

            private static ConsoleGrid.TextAlignment GetTextAlignment(string columnName)
            {
                return columnName == Strings.ColumnTarget || columnName == Strings.ColumnStatus
                    ? ConsoleGrid.TextAlignment.Left
                    : ConsoleGrid.TextAlignment.Right;
            }

            private static ConsoleGrid.RowColumnValue[] GetRowValues(PingTargetSnapshot target, DateTime now, bool shortenName, bool withAddress)
            {
                return new[]
                {
                    new ConsoleGrid.RowColumnValue(Strings.ColumnTarget, GetTargetText(target, shortenName, withAddress)),
                    new ConsoleGrid.RowColumnValue(Strings.ColumnStatus, GetStateText(target, now)),
                    new ConsoleGrid.RowColumnValue(Strings.ColumnTime, target.LastRoundTripTime.HasValue ? GetRoundTripTimeText(target.LastRoundTripTime) : EmptyValue),
                    new ConsoleGrid.RowColumnValue(Strings.ColumnRttMin, GetRoundTripTimeText(target.Minimum)),
                    new ConsoleGrid.RowColumnValue(Strings.ColumnRttMax, GetRoundTripTimeText(target.Maximum)),
                    new ConsoleGrid.RowColumnValue(Strings.ColumnRttAverage, GetRoundTripTimeText(target.Average)),
                    new ConsoleGrid.RowColumnValue(Strings.ColumnRttMedian, GetRoundTripTimeText(target.Median)),
                    new ConsoleGrid.RowColumnValue(Strings.ColumnRttPercentile95, GetRoundTripTimeText(target.Percentile95)),
                    new ConsoleGrid.RowColumnValue(Strings.ColumnRttJitter, GetRoundTripTimeText(target.Jitter)),
                    new ConsoleGrid.RowColumnValue(Strings.ColumnLost, $"{target.LostCount}/{target.SentCount} ({GetPercentageText(target.SentCount, target.LostCount)})"),
                    new ConsoleGrid.RowColumnValue(Strings.ColumnSlow, $"{target.SlowCount} ({GetPercentageText(target.ReceivedCount, target.SlowCount.GetValueOrDefault())})"),
                    new ConsoleGrid.RowColumnValue(Strings.ColumnOutages, target.OutageCount.ToString())
                };
            }

            private static string GetTargetText(PingTargetSnapshot target, bool shortenName, bool withAddress)
            {
                string name = shortenName ? GetShortName(target.Name) : target.Name;
                bool isAddressKnown = target.Address != null && !string.Equals(target.Name, target.Address, StringComparison.OrdinalIgnoreCase);

                return withAddress && isAddressKnown ? $"{name} [{target.Address}]" : name;
            }

            private static string GetStateText(PingTargetSnapshot target, DateTime now)
            {
                switch (target.State)
                {
                    case TargetState.Waiting:
                        return EmptyValue;
                    case TargetState.Reachable:
                        return target.IsSlow ? Strings.TargetSlow : Strings.TargetReachable;
                    case TargetState.Outage:
                        return string.Format(Strings.TargetOutage, GetDurationText(now.Subtract(target.OutageStartTime.Value), false));
                    case TargetState.Unreachable:
                        return Strings.TargetUnreachable;
                    case TargetState.HostNotFound:
                        return Strings.TargetHostNotFound;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(target), target.State, null);
                }
            }

            private static ConsoleColor? GetStateColor(TargetState state, bool isSlow)
            {
                switch (state)
                {
                    case TargetState.Waiting:
                        return null;
                    case TargetState.Reachable:
                        return isSlow ? ColorSlow : ColorOk;
                    case TargetState.Outage:
                        return ColorWarn;
                    default:
                        return ColorFailed;
                }
            }

            private static int GetSortRank(PingTargetSnapshot target)
            {
                switch (target.State)
                {
                    case TargetState.Outage:
                        return 0;
                    case TargetState.Unreachable:
                    case TargetState.HostNotFound:
                        return 2;
                    default:
                        return 1;
                }
            }

            private static string GetShortName(string name)
            {
                if (name.Length <= MaxNameLength || System.Net.IPAddress.TryParse(name, out _))
                {
                    return name;
                }

                string hostName = name.Split('.')[0];

                return hostName.Substring(0, Math.Min(hostName.Length, MaxNameLength));
            }
        }
    }
}
