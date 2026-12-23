using System;
using System.Collections.Generic;
using System.Linq;
using Pingt.Resources;

namespace Pingt
{
    internal static partial class Program
    {
        internal static class TargetTable
        {
            private const int MaxNameLength = 24;
            public const int MaxStatusChanges = 10;
            private const int FixedLineCount = 6;
            private const int StatusChangesHeaderLineCount = 2;
            private const int KeyHintDistance = 4;

            private static readonly Func<string>[] s_columnsToHide =
            {
                () => Strings.ColumnAddress,
                () => Strings.ColumnRttMin,
                () => Strings.ColumnRttMax,
                () => Strings.ColumnRttAverage,
                () => Strings.ColumnOutages,
                () => Strings.ColumnSent,
                () => Strings.ColumnSlow
            };

            public static List<ConsoleLine> GetScreenLines(IReadOnlyList<PingTargetSnapshot> targets, IReadOnlyList<StatusChange> statusChanges, DateTime startTime, DateTime now, int width, int height)
            {
                int visibleCount = targets.Count;
                int maxRowCount = Math.Max(height - FixedLineCount, 1);
                IReadOnlyList<PingTargetSnapshot> visibleTargets = targets;

                if (targets.Count > maxRowCount)
                {
                    visibleCount = Math.Max(maxRowCount - 1, 1);
                    visibleTargets = targets.OrderBy(GetSeverity).Take(visibleCount).ToList();
                }

                List<ConsoleLine> tableLines = GetTableLines(visibleTargets, now, width, true);

                var lines = new List<ConsoleLine>();
                lines.Add(new ConsoleLine(string.Empty, null));
                lines.Add(new ConsoleLine(GetHeaderText(targets, now.Subtract(startTime), tableLines[0].Text.Length, width), null));
                lines.Add(new ConsoleLine(string.Empty, null));
                lines.AddRange(tableLines);

                if (visibleCount < targets.Count)
                {
                    lines.Insert(lines.Count - 1, new ConsoleLine($"    {string.Format(Strings.MoreTargets, targets.Count - visibleCount)}", null));
                }

                int statusChangeCount = Math.Min(Math.Min(statusChanges.Count, MaxStatusChanges), height - lines.Count - StatusChangesHeaderLineCount);

                if (statusChangeCount > 0)
                {
                    lines.Add(new ConsoleLine(string.Empty, null));
                    lines.Add(new ConsoleLine(Strings.StatusChanges, null));
                    lines.AddRange(statusChanges.Skip(statusChanges.Count - statusChangeCount).Reverse().Select(GetStatusChangeLine));
                }

                return lines.Take(height).Select(line => line with { Text = line.Text.Substring(0, Math.Min(line.Text.Length, width)) }).ToList();
            }

            public static List<ConsoleLine> GetTableLines(IReadOnlyList<PingTargetSnapshot> targets, DateTime now)
            {
                return GetTableLines(targets, now, int.MaxValue, false);
            }

            public static List<ConsoleLine> GetOutageLines(IEnumerable<Outage> outages, DateTime startTime, DateTime now)
            {
                string dateTimeFormat = GetDateTimePattern(now.ToLocalTime().Date != startTime.ToLocalTime().Date);

                var grid = new ConsoleGrid(new[]
                {
                    new ConsoleGrid.Column(Strings.ColumnTarget, ConsoleGrid.TextAlignment.Left),
                    new ConsoleGrid.Column(Strings.ColumnStart, ConsoleGrid.TextAlignment.Left),
                    new ConsoleGrid.Column(Strings.ColumnFinish, ConsoleGrid.TextAlignment.Left),
                    new ConsoleGrid.Column(Strings.ColumnDuration, ConsoleGrid.TextAlignment.Left),
                    new ConsoleGrid.Column(Strings.ColumnLost, ConsoleGrid.TextAlignment.Right)
                });

                grid.AddColumnHeader();
                grid.AddRowLine();

                foreach (Outage outage in outages.OrderBy(outage => outage.StartTime))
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

                return grid.GetLines();
            }

            public static string GetSummaryText(IReadOnlyCollection<PingTargetSnapshot> targets)
            {
                int reachableCount = targets.Count(target => target.State == TargetState.Reachable);
                int outageCount = targets.Count(target => target.State == TargetState.Outage);
                int unreachableCount = targets.Count(target => target.State is TargetState.Unreachable or TargetState.HostNotFound);

                var parts = new List<string>();
                parts.Add(string.Format(Strings.SummaryReachable, reachableCount));

                if (outageCount > 0)
                {
                    parts.Add(string.Format(Strings.SummaryOutage, outageCount));
                }

                if (unreachableCount > 0)
                {
                    parts.Add(string.Format(Strings.SummaryUnreachable, unreachableCount));
                }

                return string.Join(", ", parts);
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

            private static string GetHeaderText(IReadOnlyCollection<PingTargetSnapshot> targets, TimeSpan duration, int tableWidth, int width)
            {
                string text = string.Format(Strings.TableStatusLine, GetDurationText(duration, false), GetSummaryText(targets));
                string keyHint = string.Format(Strings.TableKeyHint, Strings.KeyCtrlBreak, Strings.KeyCtrlC);
                string textWithKeyHint = text.PadRight(Math.Max(text.Length + KeyHintDistance, tableWidth - keyHint.Length)) + keyHint;

                return textWithKeyHint.Length <= width ? textWithKeyHint : text;
            }

            private static List<ConsoleLine> GetTableLines(IReadOnlyList<PingTargetSnapshot> targets, DateTime now, int width, bool shortenNames)
            {
                var hiddenColumns = new HashSet<string>();

                if (targets.All(target => target.Address == null || string.Equals(target.Name, target.Address, StringComparison.OrdinalIgnoreCase)))
                {
                    hiddenColumns.Add(Strings.ColumnAddress);
                }

                if (targets.All(target => !target.SlowCount.HasValue))
                {
                    hiddenColumns.Add(Strings.ColumnSlow);
                }

                List<ConsoleLine> lines = GetTableLines(targets, now, shortenNames, hiddenColumns);

                foreach (Func<string> getColumnName in s_columnsToHide)
                {
                    if (lines.Max(line => line.Text.Length) <= width)
                    {
                        break;
                    }

                    if (hiddenColumns.Add(getColumnName()))
                    {
                        lines = GetTableLines(targets, now, shortenNames, hiddenColumns);
                    }
                }

                return lines;
            }

            private static List<ConsoleLine> GetTableLines(IReadOnlyList<PingTargetSnapshot> targets, DateTime now, bool shortenNames, IReadOnlySet<string> hiddenColumns)
            {
                ConsoleGrid.Column[] columns =
                {
                    new ConsoleGrid.Column(Strings.ColumnTarget, ConsoleGrid.TextAlignment.Left),
                    new ConsoleGrid.Column(Strings.ColumnAddress, ConsoleGrid.TextAlignment.Left),
                    new ConsoleGrid.Column(Strings.ColumnStatus, ConsoleGrid.TextAlignment.Left),
                    new ConsoleGrid.Column(Strings.ColumnTime, ConsoleGrid.TextAlignment.Right),
                    new ConsoleGrid.Column(Strings.ColumnRttMin, ConsoleGrid.TextAlignment.Right),
                    new ConsoleGrid.Column(Strings.ColumnRttMax, ConsoleGrid.TextAlignment.Right),
                    new ConsoleGrid.Column(Strings.ColumnRttAverage, ConsoleGrid.TextAlignment.Right),
                    new ConsoleGrid.Column(Strings.ColumnSent, ConsoleGrid.TextAlignment.Right),
                    new ConsoleGrid.Column(Strings.ColumnLost, ConsoleGrid.TextAlignment.Right),
                    new ConsoleGrid.Column(Strings.ColumnSlow, ConsoleGrid.TextAlignment.Right),
                    new ConsoleGrid.Column(Strings.ColumnOutages, ConsoleGrid.TextAlignment.Right)
                };

                var grid = new ConsoleGrid(columns.Where(column => !hiddenColumns.Contains(column.Name)));

                grid.AddColumnHeader();
                grid.AddRowLine();

                foreach (PingTargetSnapshot target in targets)
                {
                    ConsoleGrid.RowColumnValue[] values =
                    {
                        new ConsoleGrid.RowColumnValue(Strings.ColumnTarget, shortenNames ? GetShortName(target.Name) : target.Name),
                        new ConsoleGrid.RowColumnValue(Strings.ColumnAddress, target.Address ?? EmptyValue),
                        new ConsoleGrid.RowColumnValue(Strings.ColumnStatus, GetStateText(target, now)),
                        new ConsoleGrid.RowColumnValue(Strings.ColumnTime, target.LastRoundTripTime.HasValue ? GetRoundTripTimeText(target.LastRoundTripTime) : EmptyValue),
                        new ConsoleGrid.RowColumnValue(Strings.ColumnRttMin, GetRoundTripTimeText(target.Minimum)),
                        new ConsoleGrid.RowColumnValue(Strings.ColumnRttMax, GetRoundTripTimeText(target.Maximum)),
                        new ConsoleGrid.RowColumnValue(Strings.ColumnRttAverage, GetRoundTripTimeText(target.Average)),
                        new ConsoleGrid.RowColumnValue(Strings.ColumnSent, target.SentCount.ToString()),
                        new ConsoleGrid.RowColumnValue(Strings.ColumnLost, $"{target.LostCount} ({GetPercentageText(target.SentCount, target.LostCount)})"),
                        new ConsoleGrid.RowColumnValue(Strings.ColumnSlow, $"{target.SlowCount} ({GetPercentageText(target.ReceivedCount, target.SlowCount.GetValueOrDefault())})"),
                        new ConsoleGrid.RowColumnValue(Strings.ColumnOutages, target.OutageCount.ToString())
                    };

                    grid.AddRowValues(values.Where(value => !hiddenColumns.Contains(value.ColumnName)), GetStateColor(target.State, target.IsSlow));
                }

                grid.AddRowLine();

                return grid.GetLines();
            }

            private static string GetStateText(PingTargetSnapshot target, DateTime now)
            {
                switch (target.State)
                {
                    case TargetState.Waiting:
                        return EmptyValue;
                    case TargetState.Reachable:
                        return target.IsSlow ? $"{Strings.TargetReachable} {Strings.ReplySlow}" : Strings.TargetReachable;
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

            private static int GetSeverity(PingTargetSnapshot target)
            {
                switch (target.State)
                {
                    case TargetState.Outage:
                        return 0;
                    case TargetState.Unreachable:
                    case TargetState.HostNotFound:
                        return 1;
                    default:
                        return target.IsSlow ? 2 : 3;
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
