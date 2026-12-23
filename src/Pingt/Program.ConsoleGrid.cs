using System;
using System.Collections.Generic;
using System.Text;

namespace Pingt
{
    internal static partial class Program
    {
        internal class ConsoleGrid
        {
            private const int DefaultIndent = 4;
            public const int ColumnWidthDelimiter = 2;

            private const char LineChar = '―';

            private List<Column> _columns;
            private List<Row> _rows;
            private readonly int _indent;

            public ConsoleGrid(IEnumerable<Column> columns, int indent = DefaultIndent)
            {
                _indent = indent;
                _columns = new List<Column>(columns);
                _rows = new List<Row>();
            }

            public void AddColumnHeader()
            {
                _rows.Add(new HeaderRow());
            }

            public void AddRowValues(IEnumerable<RowColumnValue> rowColumnValues)
            {
                AddRowValues(rowColumnValues, null);
            }

            public void AddRowValues(IEnumerable<RowColumnValue> rowColumnValues, ConsoleColor? rowColor)
            {
                var textRow = new TextRow(rowColor);
                foreach (RowColumnValue rowColumnValue in rowColumnValues)
                {
                    textRow.Values.Add(rowColumnValue.ColumnName, rowColumnValue.Value);
                }

                _rows.Add(textRow);
            }

            public void AddRowLine()
            {
                _rows.Add(new LineRow());
            }

            public void WriteLinesToConsole()
            {
                WriteLines(GetLines());
            }

            public List<ConsoleLine> GetLines()
            {
                var lines = new List<ConsoleLine>();

                // Measure max row length
                var columnWidths = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                var columns = new Dictionary<string, Column>();

                foreach (Column column in _columns)
                {
                    columnWidths.Add(column.Name, column.MinimumWidth);
                    columns.Add(column.Name, column);
                }

                int maxRowLength = 0;

                foreach (Row row in _rows)
                {
                    if (row.GetType() == typeof(HeaderRow))
                    {
                        int currentRowWidth = _indent + (ColumnWidthDelimiter * _columns.Count - 1);

                        foreach (Column column in _columns)
                        {
                            columnWidths[column.Name] = Math.Max(columnWidths[column.Name], column.Name.Length);
                            currentRowWidth += columnWidths[column.Name];
                        }

                        maxRowLength = Math.Max(maxRowLength, currentRowWidth);
                    }
                    else if (row.GetType() == typeof(TextRow))
                    {
                        int currentRowWidth = _indent + (ColumnWidthDelimiter * _columns.Count - 1);

                        foreach (KeyValuePair<string, string> rowColumnValue in ((TextRow)row).Values)
                        {
                            columnWidths[rowColumnValue.Key] = Math.Max(columnWidths[rowColumnValue.Key], rowColumnValue.Value.Length);
                            currentRowWidth += columnWidths[rowColumnValue.Key];
                        }

                        maxRowLength = Math.Max(maxRowLength, currentRowWidth);
                    }
                    else if (row.GetType() == typeof(LineRow))
                    {
                        // NOP
                    }
                    else
                    {
                        throw new Exception($"Invalid row type: {typeof(LineRow)}");
                    }
                }

                // Output
                foreach (Row row in _rows)
                {
                    if (row.GetType() == typeof(HeaderRow))
                    {
                        var stringBuilder = new StringBuilder();

                        foreach (Column column in _columns)
                        {
                            if (stringBuilder.Length > 0)
                            {
                                stringBuilder.Append(new string(' ', ColumnWidthDelimiter));
                            }

                            switch (column.TextAlignment)
                            {
                                case TextAlignment.Left:
                                    stringBuilder.Append(column.Name.PadRight(columnWidths[column.Name]));
                                    break;
                                case TextAlignment.Right:
                                    stringBuilder.Append(column.Name.PadLeft(columnWidths[column.Name]));
                                    break;
                                default:
                                    throw new Exception($"Invalid text alignment: {column.TextAlignment}");
                            }
                        }

                        stringBuilder.Insert(0, new string(' ', _indent));

                        lines.Add(new ConsoleLine(stringBuilder.ToString(), null));
                    }
                    else if (row.GetType() == typeof(TextRow))
                    {
                        var textRow = (TextRow)row;

                        var stringBuilder = new StringBuilder();

                        foreach (Column column in _columns)
                        {
                            if (stringBuilder.Length > 0)
                            {
                                stringBuilder.Append(new string(' ', ColumnWidthDelimiter));
                            }

                            string value = null;
                            if (!textRow.Values.TryGetValue(column.Name, out value))
                            {
                                value = string.Empty;
                            }

                            switch (column.TextAlignment)
                            {
                                case TextAlignment.Left:
                                    stringBuilder.Append(value.PadRight(columnWidths[column.Name]));
                                    break;
                                case TextAlignment.Right:
                                    stringBuilder.Append(value.PadLeft(columnWidths[column.Name]));
                                    break;
                                default:
                                    throw new Exception($"Invalid text alignment: {column.TextAlignment}");
                            }
                        }

                        stringBuilder.Insert(0, new string(' ', _indent));

                        lines.Add(new ConsoleLine(stringBuilder.ToString(), textRow.Color));
                    }
                    else if (row.GetType() == typeof(LineRow))
                    {
                        lines.Add(new ConsoleLine($"{"".PadRight(_indent)}{new string(LineChar, maxRowLength - _indent - 1)}", null));
                    }
                    else
                    {
                        throw new Exception($"Invalid row type: {typeof(LineRow)}");
                    }
                }

                return lines;
            }

            #region Nested Classes

            public enum TextAlignment : byte
            {
                Left = 0,
                Right = 1
            }

            public class Column
            {
                public Column(string name, TextAlignment textAlignment, int minimumWidth = 0)
                {
                    Name = name;
                    TextAlignment = textAlignment;
                    MinimumWidth = minimumWidth;
                }

                public string Name { get; }
                public TextAlignment TextAlignment { get; }
                public int MinimumWidth { get; }
            }

            public class RowColumnValue
            {
                public RowColumnValue(string columnName, string value)
                {
                    ColumnName = columnName;
                    Value = value;
                }

                public string ColumnName { get; }
                public string Value { get; }
            }

            private abstract class Row
            {
            }

            private class TextRow : Row
            {
                public TextRow(ConsoleColor? color)
                {
                    Values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    Color = color;
                }

                public Dictionary<string, string> Values { get; } // ColumnName, Value
                public ConsoleColor? Color { get; }
            }

            private class LineRow : Row
            {
            }

            private class HeaderRow : Row
            {
            }

            #endregion
        }
    }
}
