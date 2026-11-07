
namespace Pingt
{
    internal static partial class Program
    {
        private class Argument
        {
            public Argument(ArgumentType argumentType, object value)
            {
                ArgumentType = argumentType;
                Value = value;
            }

            public ArgumentType ArgumentType { get; }
            public object Value { get; }
        }
    }
}
