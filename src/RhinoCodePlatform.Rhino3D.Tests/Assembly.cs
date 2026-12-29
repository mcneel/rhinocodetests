using System;
using System.Threading;
using NUnit.Framework;

// NUnit skips STA tests on macOS
#if WINDOWS
// https://mcneel.myjetbrains.com/youtrack/issue/RH-84783
[assembly: Apartment(ApartmentState.STA)]
#endif
