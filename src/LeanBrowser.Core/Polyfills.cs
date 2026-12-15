#if NETFRAMEWORK
namespace System.Runtime.CompilerServices
{
    // Lets C# records / init-only setters compile for .NET Framework 4.8.
    internal static class IsExternalInit { }
}
#endif
