using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace CaiDesktop
{
    internal static class DockActions
    {
        static object Member(object source,string member,BindingFlags flags,params object[] args)
            =>source.GetType().InvokeMember(member,flags,null,source,args);
        static void Release(object obj){if(obj!=null && Marshal.IsComObject(obj))Marshal.ReleaseComObject(obj);}
        internal static string ExplorerFolder(IntPtr target)
        {
            if(target==IntPtr.Zero)return null;
            object shell=null,windows=null;
            try{
                shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application",true));
                windows=Member(shell,"Windows",BindingFlags.InvokeMethod);
                int count=Convert.ToInt32(Member(windows,"Count",BindingFlags.GetProperty));
                for(int index=0;index<count;index++){
                    object window=null;
                    try{
                        window=Member(windows,"Item",BindingFlags.InvokeMethod,index);
                        if(window==null || Convert.ToInt64(Member(window,"HWND",BindingFlags.GetProperty))!=target.ToInt64())continue;
                        var location=Member(window,"LocationURL",BindingFlags.GetProperty) as string;
                        if(Uri.TryCreate(location,UriKind.Absolute,out var uri)&&uri.IsFile&&Directory.Exists(uri.LocalPath))return uri.LocalPath;
                    }catch(TargetInvocationException){} finally{Release(window);}
                }
            }catch(Exception){}finally{Release(windows);Release(shell);}
            return null;
        }
    }
}
