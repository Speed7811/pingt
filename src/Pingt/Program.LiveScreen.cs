using System;
using System.Collections.Generic;

namespace Pingt
{
    internal static partial class Program
    {
        private sealed class LiveScreen : IDisposable
        {
            private readonly List<ConsoleLine> _lines = new List<ConsoleLine>();
            private int _top;
            private int _width;
            private int _height;

            public LiveScreen()
            {
                Console.CursorVisible = false;
            }

            public void Draw(Func<int, int, List<ConsoleLine>> getLines)
            {
                try
                {
                    int width = Console.WindowWidth;
                    int height = Console.WindowHeight;

                    if (_lines.Count > 0 && (width != _width || height != _height))
                    {
                        ClearWindow(width, height);
                    }

                    _width = width;
                    _height = height;

                    List<ConsoleLine> lines = getLines(Math.Max(width - 1, 1), Math.Max(height - 1, 1));

                    Extend(lines.Count);

                    for (int index = 0; index <= _lines.Count - 1; index++)
                    {
                        ConsoleLine line = index < lines.Count ? lines[index] : new ConsoleLine(string.Empty, null);

                        if (_lines[index] != line)
                        {
                            WriteAt(_top + index, line, width - 1);
                            _lines[index] = line;
                        }
                    }

                    Console.SetCursorPosition(0, _top + _lines.Count);
                }
                catch (ArgumentOutOfRangeException)
                {
                    _width = 0;
                }
            }

            public void Clear()
            {
                try
                {
                    for (int index = 0; index <= _lines.Count - 1; index++)
                    {
                        WriteAt(_top + index, new ConsoleLine(string.Empty, null), Console.WindowWidth - 1);
                    }

                    if (_lines.Count > 0)
                    {
                        Console.SetCursorPosition(0, _top);
                    }
                }
                catch (ArgumentOutOfRangeException)
                {
                    Console.WriteLine();
                    Console.Out.Flush();
                }

                _lines.Clear();
            }

            public void Dispose()
            {
                Console.CursorVisible = true;
            }

            private void Extend(int lineCount)
            {
                if (lineCount <= _lines.Count)
                {
                    return;
                }

                if (_lines.Count > 0)
                {
                    Console.SetCursorPosition(0, _top + _lines.Count);
                }

                while (_lines.Count < lineCount)
                {
                    Console.WriteLine();
                    _lines.Add(new ConsoleLine(string.Empty, null));
                }

                Console.Out.Flush();

                _top = Math.Max(Console.CursorTop - _lines.Count, 0);
            }

            private void ClearWindow(int width, int height)
            {
                int windowTop = Console.WindowTop;

                for (int row = 0; row <= height - 1; row++)
                {
                    WriteAt(windowTop + row, new ConsoleLine(string.Empty, null), row < height - 1 ? width : width - 1);
                }

                Console.SetCursorPosition(0, windowTop);

                _lines.Clear();
            }

            private static void WriteAt(int top, ConsoleLine line, int width)
            {
                Console.SetCursorPosition(0, top);

                if (line.Color.HasValue)
                {
                    Console.ForegroundColor = line.Color.Value;
                }

                Console.Write(line.Text.PadRight(Math.Max(width, 0)));
                Console.Out.Flush();
                Console.ResetColor();
            }
        }
    }
}
