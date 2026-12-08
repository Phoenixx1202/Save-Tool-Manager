using System;
using System.IO;
public static class SaveToolProfile
{
    public static byte[] Avatar(string root,int user)
    {
        string directory=Path.Combine(root,"system_data/priv/cache/profile","0x"+user.ToString("X8"));
        foreach(string name in new[]{"avatar.png","avatar128.dds","avatar64.dds"}){
            string path=Path.Combine(directory,name);
            if(File.Exists(path) && new FileInfo(path).Length<=4*1024*1024)return File.ReadAllBytes(path);
        }
        return null;
    }
    // Decode the console's small DXT5 avatar on the CPU, avoiding platform
    // dependencies on compressed UI texture support. Result is bottom-up RGBA.
    public static byte[] DecodeDds(byte[] data,out int width,out int height)
    {
        if(data.Length<128 || System.Text.Encoding.ASCII.GetString(data,0,4)!="DDS " || System.Text.Encoding.ASCII.GetString(data,84,4)!="DXT5")throw new InvalidDataException("Avatar DDS format");
        height=BitConverter.ToInt32(data,12);width=BitConverter.ToInt32(data,16);
        if(width<4||height<4||width>512||height>512||width%4!=0||height%4!=0||data.Length<128+width*height)throw new InvalidDataException("Avatar DDS dimensions");
        var output=new byte[width*height*4];int at=128;var colors=new int[16];var alpha=new int[8];
        for(int by=0;by<height;by+=4)for(int bx=0;bx<width;bx+=4){
            alpha[0]=data[at];alpha[1]=data[at+1];
            if(alpha[0]>alpha[1])for(int i=1;i<=6;i++)alpha[i+1]=((7-i)*alpha[0]+i*alpha[1])/7;
            else{for(int i=1;i<=4;i++)alpha[i+1]=((5-i)*alpha[0]+i*alpha[1])/5;alpha[6]=0;alpha[7]=255;}
            ulong abits=0;for(int i=0;i<6;i++)abits|=(ulong)data[at+2+i]<<(8*i);
            for(int c=0;c<2;c++){int value=data[at+8+c*2]|data[at+9+c*2]<<8;colors[c*4]=((value>>11)&31)*255/31;colors[c*4+1]=((value>>5)&63)*255/63;colors[c*4+2]=(value&31)*255/31;}
            for(int c=0;c<3;c++){colors[8+c]=(2*colors[c]+colors[4+c])/3;colors[12+c]=(colors[c]+2*colors[4+c])/3;}
            uint bits=BitConverter.ToUInt32(data,at+12);
            for(int i=0;i<16;i++){int color=(int)((bits>>(2*i))&3)*4;int pixel=((height-1-(by+i/4))*width+bx+i%4)*4;
                output[pixel]=(byte)colors[color];output[pixel+1]=(byte)colors[color+1];output[pixel+2]=(byte)colors[color+2];output[pixel+3]=(byte)alpha[(int)((abits>>(3*i))&7)];}
            at+=16;
        }
        return output;
    }
}
