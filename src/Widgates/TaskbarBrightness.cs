using System;
using System.Collections;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Widgates
{
    internal static class TaskbarBrightness
    {
        internal static Task<int?> ReadAsync() { return Task.Run(() => Use(null)); }
        internal static Task<int?> SetAsync(int level)
        {
            return Task.Run(() => Use((byte)Math.Min(100, Math.Max(0, level))));
        }

        private static int? Use(byte? level)
        {
            object locator = null, service = null, instances = null;
            try
            {
                locator = Activator.CreateInstance(Type.GetTypeFromProgID("WbemScripting.SWbemLocator", true));
                service = ComDispatch.Call(locator, "ConnectServer", ".", @"root\WMI");
                if (service == null) return null;
                if (level.HasValue && !Apply(service, level.Value)) return null;
                instances = ComDispatch.Call(service, "ExecQuery", "SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active = TRUE");
                foreach (var instance in (IEnumerable)instances)
                {
                    try { return Convert.ToInt32(ComDispatch.Get(instance, "CurrentBrightness")); }
                    finally { ComDispatch.Release(instance); }
                }
            }
            catch (COMException) { }
            catch (TargetInvocationException) { }
            catch (MissingMemberException) { }
            catch (InvalidCastException) { }
            catch (UnauthorizedAccessException) { }
            finally
            {
                ComDispatch.Release(instances);
                ComDispatch.Release(service);
                ComDispatch.Release(locator);
            }
            return null;
        }

        private static bool Apply(object service, byte level)
        {
            object instances = null;
            try
            {
                instances = ComDispatch.Call(service, "ExecQuery", "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active = TRUE");
                foreach (var instance in (IEnumerable)instances)
                {
                    object methods = null, method = null, input = null, parameters = null, output = null;
                    try
                    {
                        methods = ComDispatch.Get(instance, "Methods_");
                        method = ComDispatch.Call(methods, "Item", "WmiSetBrightness");
                        input = ComDispatch.Get(method, "InParameters");
                        parameters = ComDispatch.Call(input, "SpawnInstance_");
                        SetParameter(parameters, "Timeout", 0u);
                        SetParameter(parameters, "Brightness", level);
                        output = ComDispatch.Call(instance, "ExecMethod_", "WmiSetBrightness", parameters);
                        var status = output == null ? null : ComDispatch.Get(output, "ReturnValue");
                        return status != null && Convert.ToUInt32(status) == 0;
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
