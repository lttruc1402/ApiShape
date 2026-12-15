global using System.Reflection;
global using System.Collections.Frozen;
global using System.Diagnostics.CodeAnalysis;
global using System.Runtime.InteropServices;
global using ApiShape.Internal;
global using System.Collections.Concurrent;
#if !NET9_0_OR_GREATER
// System.Threading.Lock arrived in .NET 9; a plain object is the same monitor lock before that.
global using Lock = System.Object;
#endif
