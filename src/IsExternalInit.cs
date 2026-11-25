// net48 does not ship IsExternalInit, which the C# 9 compiler needs in order to
// emit init-only setters and records. Five lines, no behaviour.
namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit
    {
    }
}