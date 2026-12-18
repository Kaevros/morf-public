using System;
using System.Collections;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Widgates
{
    internal static class TaskbarBrightness
    {
        private static readonly object Sync = new object();

        internal static Task<int?> ReadAsync() { return Task.Run(() => Use(null)); }
        internal static Task<int?> SetAsync(int level)
        {
            return Task.Run(() => Use((byte)Math.Min(100, Math.Max(0, level))));
        }

        internal static int StepWheel(int current, int delta, ref int remainder)
        {
            int clamped = Math.Max(0, Math.Min(100, current));
            if (delta == 0) return clamped;
            if ((remainder > 0 && delta < 0) || (remainder < 0 && delta > 0)) remainder = 0;
            int total = remainder + delta;
            int steps = total / 120;
            remainder = total % 120;
            if (steps == 0) return clamped;
            int next = Math.Max(0, Math.Min(100, clamped + steps));
            if (next == 0 || next == 100) remainder = 0;
            return next;
        }

        internal static bool IsMethodSuccess(object returnValue)
        {
            if (returnValue == null) return true;
            if (returnValue is bool) return (bool)returnValue;
            try { return Convert.ToInt64(returnValue) == 0; }
            catch (FormatException) { return false; }
            catch (InvalidCastException) { return false; }
            catch (OverflowException) { return false; }
        }

        private static int? Use(byte? level)
        {
            lock (Sync)
            {
                object locator = null, service = null, instances = null;
                try
                {
                    locator = Activator.CreateInstance(Type.GetTypeFromProgID("WbemScripting.SWbemLocator", true));
                    service = ComDispatch.Call(locator, "ConnectServer", ".", @"root\WMI");
                    if (service == null) return null;
                    if (level.HasValue && !Apply(service, level.Value)) return null;
                    instances = ComDispatch.Call(service, "ExecQuery", "SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active = TRUE");
                    if (instances != null)
                    {
                        foreach (var instance in (IEnumerable)instances)
                        {
                            try { return Convert.ToInt32(ComDispatch.Get(instance, "CurrentBrightness")); }
                            finally { ComDispatch.Release(instance); }
                        }
                    }
                    if (level.HasValue) return (int)level.Value;
                }
                catch (COMException) { }
                catch (TargetInvocationException) { }
                catch (MissingMemberException) { }
                catch (InvalidCastException) { }
                catch (UnauthorizedAccessException) { }
                catch (InvalidOperationException) { }
                catch (NullReferenceException) { }
                catch (ArgumentException) { }
                finally
                {
                    ComDispatch.Release(instances);
                    ComDispatch.Release(service);
                    ComDispatch.Release(locator);
                }
                return null;
            }
        }

        private static bool Apply(object service, byte level)
        {
            object instances = null;
            try
            {
                instances = ComDispatch.Call(service, "ExecQuery", "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active = TRUE");
                if (instances == null) return false;
                foreach (var instance in (IEnumerable)instances)
                {
                    object methods = null, method = null, input = null, parameters = null, output = null;
                    try
                    {
                        methods = ComDispatch.Get(instance, "Methods_");
                        method = ComDispatch.Call(methods, "Item", "WmiSetBrightness");
                        input = ComDispatch.Get(method, "InParameters");
                        parameters = ComDispatch.Call(input, "SpawnInstance_");
                        SetParameter(parameters, "Timeout", 0);
                        SetParameter(parameters, "Brightness", level);
                        output = ComDispatch.Call(instance, "ExecMethod_", "WmiSetBrightness", parameters);
                        return IsMethodSuccess(TryReadReturnValue(output));
                    }
                    finally
                    {
                        ComDispatch.Release(output);
                        ComDispatch.Release(parameters);
                        ComDispatch.Release(input);
                        ComDispatch.Release(method);
                        ComDispatch.Release(methods);
                        ComDispatch.Release(instance);
                    }
                }
            }
            finally { ComDispatch.Release(instances); }
            return false;
        }

        private static object TryReadReturnValue(object output)
        {
            if (output == null) return null;
            try { return ComDispatch.Get(output, "ReturnValue"); }
            catch (COMException) { return null; }
            catch (MissingMemberException) { return null; }
            catch (TargetInvocationException) { return null; }
        }

        private static void SetParameter(object parameters, string name, object value)
        {
            object properties = null, property = null;
            try
            {
                properties = ComDispatch.Get(parameters, "Properties_");
                property = ComDispatch.Call(properties, "Item", name);
                ComDispatch.Set(property, "Value", value);
            }
            finally { ComDispatch.Release(property); ComDispatch.Release(properties); }
        }
    }
}
