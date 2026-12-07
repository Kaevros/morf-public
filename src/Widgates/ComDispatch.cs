using System;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Widgates
{
    internal static class ComDispatch
    {
        internal static object Get(object target, string member)
        {
            return target.GetType().InvokeMember(member, BindingFlags.GetProperty, null, target, null);
        }

        internal static object Call(object target, string member, params object[] arguments)
        {
            return target.GetType().InvokeMember(member, BindingFlags.InvokeMethod, null, target, arguments);
        }

        internal static void Set(object target, string member, object value)
        {
            target.GetType().InvokeMember(member, BindingFlags.SetProperty, null, target, new[] { value });
        }

        internal static void Release(object target)
        {
            if (target != null && Marshal.IsComObject(target)) Marshal.ReleaseComObject(target);
        }
    }
}
