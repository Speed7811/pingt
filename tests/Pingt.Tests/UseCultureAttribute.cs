using System.Globalization;
using System.Reflection;
using Xunit.Sdk;

namespace Pingt.Tests
{
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
    public sealed class UseCultureAttribute : BeforeAfterTestAttribute
    {
        private readonly CultureInfo _culture;
        private CultureInfo _previousCulture;
        private CultureInfo _previousUICulture;

        public UseCultureAttribute(string cultureName)
        {
            _culture = CultureInfo.GetCultureInfo(cultureName);
        }

        public override void Before(MethodInfo methodUnderTest)
        {
            _previousCulture = CultureInfo.CurrentCulture;
            _previousUICulture = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentCulture = _culture;
            CultureInfo.CurrentUICulture = _culture;
        }

        public override void After(MethodInfo methodUnderTest)
        {
            CultureInfo.CurrentCulture = _previousCulture;
            CultureInfo.CurrentUICulture = _previousUICulture;
        }
    }
}
