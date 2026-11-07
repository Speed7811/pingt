using System;

namespace Pingt
{
    internal class ParameterException : Exception
    {
        public ParameterException(string message) : base(message)
        {
        }
    }
}
