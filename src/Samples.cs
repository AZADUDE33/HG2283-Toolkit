using System;
using System.Text;

// Synthetic sample datasets. They do not contain paths to Windows devices.
internal static class Samples
{
    internal static DiskChoice[] Disks()
    {
        return new[] {
            new DiskChoice { Name="Patriot P320", Number=0, Key="demo-a", Bus="NVMe", Patriot=true },
            new DiskChoice { Name="NVMe Pro 2 TB", Number=1, Key="demo-b", Bus="NVMe" },
            new DiskChoice { Name="Archive HDD 4 TB", Number=2, Key="demo-c", Bus="SATA" },
            new DiskChoice { Name="External SSD", Number=3, Key="demo-d", Bus="USB UASP" }
        };
    }

    internal static DiskReport Load(DiskChoice choice)
    {
        int index=choice.Number;
        if(choice.Path!=null || index<0 || index>3 || choice.Key!=Disks()[index].Key)
            throw new InvalidOperationException("Нет такого примера.");
        var r=new DiskReport {Model=choice.Name, Bus=choice.Bus, Number=index,
            Bytes=new ulong[]{1024209543168,2000398934016,4000787030016,128035676160}[index],
            LogicalSectorSize=index==1?4096:512, Firmware=new[]{"APF1M3R0","G3.17","2A01",""}[index]};
        if(index==3) {r.Note="USB-мост не передал SMART.";return r;}
        r.Temperature=new[]{35,54,37}[index]; r.Trim=index<2; r.SeekPenalty=index==2;
        if(index==2)
        {
            r.PredictFailure=false;
            var ata=new byte[512];
            ata[0]=16;
            for(int i=0;i<9;i++)
            {
                int p=2+12*i;
                ata[p]=new byte[]{1,3,4,5,7,9,12,194,197}[i];ata[p+1]=3;
                ata[p+3]=100;ata[p+4]=98;
                ata[p+5]=new byte[]{0,43,22,0,0,134,11,37,0}[i];
            }
            for(int i=0;i<511;i++)ata[511]=unchecked((byte)(ata[511]-ata[i]));
            r.Pages.Add("ata",ata);return r;
        }
        var c=new byte[4096];var n=new byte[4096];var s=new byte[512];var f=new byte[512];
        Encoding.ASCII.GetBytes(r.Model).CopyTo(c,24);
        Encoding.ASCII.GetBytes(r.Firmware).CopyTo(c,64);
        Encoding.ASCII.GetBytes(r.Firmware).CopyTo(f,8);
        f[0]=1; c[260]=(byte)(index==0?2:4);
        if(index==1)Encoding.ASCII.GetBytes("G3.16").CopyTo(f,16);
        BitConverter.GetBytes(r.Bytes/(ulong)r.LogicalSectorSize).CopyTo(n,0);
        n[130]=(byte)(index==1?12:9);
        BitConverter.GetBytes((ushort)(r.Temperature.Value+273)).CopyTo(s,1);
        if(index==1)s[0]=9;
        s[3]=(byte)(index==1?4:100);s[4]=10;s[5]=(byte)(index==1?96:2);
        long[] numbers={64899104,28743015,142188207,89219774,3962,87,1264,2,index*5,12};
        for(int i=0;i<numbers.Length;i++)BitConverter.GetBytes(numbers[i]).CopyTo(s,32+i*16);
        r.Pages.Add("controller",c);r.Pages.Add("ns",n);r.Pages.Add("smart",s);r.Pages.Add("slot",f);
        return r;
    }
    internal static byte[] Flash()
    {
        var ids=new byte[512];
        for(int i=0;i<16;i++)new byte[]{173,126,40,11,0,192,0,0}.CopyTo(ids,i*8);
        return ids;
    }
    internal static void SelfTest()
    {
        foreach(var d in Disks())
        {
            var r=Load(d);
            if(!String.IsNullOrEmpty(d.Path) || d.Rom || r.Bytes==0 ||
               (d.Number<2 && Health.Details(r.Pages["smart"]).Length!=16))
                throw new InvalidOperationException("Sample validation failed");
        }
        Qualification.Fid(Flash());
    }
}
