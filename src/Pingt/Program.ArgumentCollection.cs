using System.Collections;
using System.Collections.Generic;

namespace Pingt
{
    internal static partial class Program
    {
        private class ArgumentCollection : IEnumerable<Argument>
        {
            private List<Argument> _argumentList;
            private Dictionary<ArgumentType, Argument> _argumentDictionary = new Dictionary<ArgumentType, Argument>();

            public ArgumentCollection()
            {
                _argumentList = new List<Argument>();
                _argumentDictionary = new Dictionary<ArgumentType, Argument>();
            }

            public void Add(ArgumentType argumentType)
            {
                Add(argumentType, null);
            }

            public void Add(ArgumentType argumentType, object value)
            {
                var argument = new Argument(argumentType, value);
                _argumentList.Add(argument);
                _argumentDictionary.Add(argumentType, argument);
            }

            public bool IsSet(ArgumentType argumentType)
            {
                return _argumentDictionary.ContainsKey(argumentType);
            }

            public object this[ArgumentType argumentType]
            {
                get
                {
                    return _argumentDictionary[argumentType].Value;
                }
            }

            public IEnumerator<Argument> GetEnumerator()
            {
                return _argumentList.GetEnumerator();
            }

            IEnumerator IEnumerable.GetEnumerator()
            {
                return _argumentList.GetEnumerator();
            }
        }
    }
}
