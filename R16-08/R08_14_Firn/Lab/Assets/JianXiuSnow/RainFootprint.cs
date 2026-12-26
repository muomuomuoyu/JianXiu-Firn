using System;
using System.IO;
using System.Security.Cryptography;
using UnityEngine;

namespace JianXiu.Snow
{
    internal static class RainFootprint
    {
        internal static Lazy<byte[]> SourceDigest(string archive)
        {
            return new Lazy<byte[]>(() => {
                using(var original=File.OpenRead(archive))
                using(var sha=SHA256.Create())return sha.ComputeHash(original);
            });
        }

        internal static uint[] Load(string archive, int vertices, bool joined = false, Lazy<byte[]> source = null)
        {
            string path=archive+(joined ? ".rain.joins" : ".rain");
            if (!File.Exists(path))return Array.Empty<uint>();
            try {
                using (var f=new BinaryReader(File.OpenRead(path))) {
                    if(f.ReadUInt32()!=(joined ? 0x4a52584aU : 0x4652584aU) || f.ReadUInt32()!=1)throw new InvalidDataException("Unsupported rain footprint");
                    int n=f.ReadInt32(), total=f.ReadInt32();
                    if(n<0 || n>vertices || total!=vertices || f.BaseStream.Length!=48L+4L*n)
                        throw new InvalidDataException("Invalid rain footprint layout");
                    byte[] digest=f.ReadBytes(32);
                    byte[] actual=(source ?? SourceDigest(archive)).Value;
                    for(int i=0;i<32;i++)if(actual[i]!=digest[i])throw new InvalidDataException("Rain footprint belongs to another receiver");
                    var ids=new uint[n];
                    for(int i=0;i<n;i++){
                        uint id=f.ReadUInt32();
                        if(id>=vertices || (i>0 && id<=ids[i-1]))throw new InvalidDataException("Invalid rain footprint vertex");
                        ids[i]=id;
                    }
                    return ids;
                }
            }catch(Exception error){
                Debug.LogWarning("Ignoring rain footprint: "+error.Message);
                return Array.Empty<uint>();
            }
        }
    }
}
