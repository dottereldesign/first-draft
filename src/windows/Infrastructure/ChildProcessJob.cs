using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace MusicLab;

// A Windows job closes every attached helper if First Draft exits, including after a crash.
sealed class ChildProcessJob : IDisposable
{
    const uint KillOnJobClose=0x00002000;
    readonly SafeFileHandle handle;

    ChildProcessJob(SafeFileHandle handle)=>this.handle=handle;

    public static ChildProcessJob Attach(Process process)
    {
        var handle=CreateJobObject(IntPtr.Zero,null);
        if(handle.IsInvalid)throw new Win32Exception(Marshal.GetLastWin32Error());
        var job=new ChildProcessJob(handle);
        try
        {
            var info=new ExtendedLimitInformation();info.BasicLimitInformation.LimitFlags=KillOnJobClose;
            int size=Marshal.SizeOf<ExtendedLimitInformation>();IntPtr pointer=Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(info,pointer,false);
                if(!SetInformationJobObject(handle,9,pointer,(uint)size))throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            finally{Marshal.FreeHGlobal(pointer);}
            if(!AssignProcessToJobObject(handle,process.Handle))throw new Win32Exception(Marshal.GetLastWin32Error());
            return job;
        }
        catch{job.Dispose();throw;}
    }

    public void Dispose()=>handle.Dispose();

    [StructLayout(LayoutKind.Sequential)]struct BasicLimitInformation
    {
        public long PerProcessUserTimeLimit,PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize,MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass,SchedulingClass;
    }
    [StructLayout(LayoutKind.Sequential)]struct IoCounters
    {
        public ulong ReadOperationCount,WriteOperationCount,OtherOperationCount,ReadTransferCount,WriteTransferCount,OtherTransferCount;
    }
    [StructLayout(LayoutKind.Sequential)]struct ExtendedLimitInformation
    {
        public BasicLimitInformation BasicLimitInformation;
        public IoCounters IoInfo;
        public UIntPtr ProcessMemoryLimit,JobMemoryLimit,PeakProcessMemoryUsed,PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern SafeFileHandle CreateJobObject(IntPtr attributes,string? name);
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool SetInformationJobObject(SafeFileHandle job,int informationClass,IntPtr information,uint length);
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool AssignProcessToJobObject(SafeFileHandle job,IntPtr process);
}
