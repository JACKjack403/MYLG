using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text.RegularExpressions;

namespace OCLive
{
    // OpenCV CAP_DSHOW indexes the video capture monikers in this order.
    // Reading property bags lists cameras without starting a video stream.
    public sealed class CameraDevice
    {
        public int Index;
        public string Name, Key;
        public bool Virtual, Infrared;
        public string Label { get { return Name + (Virtual ? "（虚拟）" : Infrared ? "（红外）" : ""); } }

        [ComImport, Guid("29840822-5B84-11D0-BD3B-00A0C911CE86"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ICreateDevEnum
        {
            [PreserveSig] int CreateClassEnumerator(ref Guid category, out IEnumMoniker list, int flags);
        }

        [ComImport, Guid("55272A00-42CB-11CE-8135-00AA004BB851"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyBag
        {
            [PreserveSig] int Read([MarshalAs(UnmanagedType.LPWStr)] string key,
                [MarshalAs(UnmanagedType.Struct)] out object value, IntPtr log);
        }

        static string Read(IPropertyBag bag,string key)
        {
            object value;
            return bag.Read(key,out value,IntPtr.Zero)==0 ? Convert.ToString(value) : "";
        }

        public static List<CameraDevice> List()
        {
            var devices = new List<CameraDevice>();
            var category = new Guid("860BB310-5D01-11D0-BD3B-00A0C911CE86");
            var system = new Guid("62BE5D10-60EB-11D0-BD3B-00A0C911CE86");
            var iid = typeof(IPropertyBag).GUID;
            var factory = (ICreateDevEnum)Activator.CreateInstance(Type.GetTypeFromCLSID(system));
            IEnumMoniker list=null;
            try
            {
                int result=factory.CreateClassEnumerator(ref category,out list,0);
                Marshal.ThrowExceptionForHR(result);
                if (result!=0 || list==null) return devices;
                var item=new IMoniker[1];
                int index=0;
                while (list.Next(1,item,IntPtr.Zero)==0)
                {
                    int slot=index++;
                    object storage=null;
                    try
                    {
                        item[0].BindToStorage(null,null,ref iid,out storage);
                        var bag=(IPropertyBag)storage;
                        string name=Read(bag,"FriendlyName");
                        if (String.IsNullOrWhiteSpace(name)) name=Read(bag,"Description");
                        string id=Read(bag,"DevicePath");
                        if (String.IsNullOrEmpty(id)) item[0].GetDisplayName(null,null,out id);
                        if (String.IsNullOrWhiteSpace(name)) name="未命名视频设备 "+(slot+1);
                        devices.Add(new CameraDevice {
                            Index=slot, Name=name, Key=id,
                            Virtual=Regex.IsMatch(name,@"virtual|虚拟|OBS Camera|ManyCam|ToDesk",RegexOptions.IgnoreCase),
                            Infrared=Regex.IsMatch(name,@"\bIR\b|infrared|红外",RegexOptions.IgnoreCase)
                        });
                    }
                    catch (COMException) { /* Ignore broken registrations, preserving slot numbers. */ }
                    finally
                    {
                        if (storage!=null) Marshal.ReleaseComObject(storage);
                        Marshal.ReleaseComObject(item[0]);
                    }
                }
            }
            finally
            {
                if (list!=null) Marshal.ReleaseComObject(list);
                Marshal.ReleaseComObject(factory);
            }
            return devices;
        }
    }
}
