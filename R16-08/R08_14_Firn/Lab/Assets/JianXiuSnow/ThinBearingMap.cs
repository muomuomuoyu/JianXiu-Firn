using System;
using System.IO;
using System.Security.Cryptography;
using UnityEngine;

namespace JianXiu.Snow
{
    internal static class ThinBearingMap
    {
        // Sorted pairs of bearing-row index and finite positive clearance bits. Original bearing bytes stay signed.
        internal static uint[] Load(string bearingPath, int rows)
        {
            string path=bearingPath+".film";
            if(!File.Exists(path))return Array.Empty<uint>();
            try {
                using(var file=new BinaryReader(File.OpenRead(path))){
                    if(file.ReadUInt32()!=0x4246584au || file.ReadUInt32()!=1)throw new InvalidDataException("Invalid thin bearing version");
                    int count=file.ReadInt32();
                    if(count<0 || count>rows || file.ReadInt32()!=rows || file.BaseStream.Length!=48L+8L*count)
                        throw new InvalidDataException("Invalid thin bearing size");
                    byte[] expected=file.ReadBytes(32);
                    using(var source=File.OpenRead(bearingPath))
                    using(var sha=SHA256.Create()){
                        byte[] actual=sha.ComputeHash(source);
                        for(int i=0;i<actual.Length;i++)if(actual[i]!=expected[i])throw new InvalidDataException("Thin bearing belongs to another survey");
                    }
                    uint[] records=new uint[count*2];
                    for(int i=0;i<records.Length;i+=2){
                        uint row=file.ReadUInt32(),span=file.ReadUInt32();
                        // Compare positive binary32 bit patterns, including NaN/infinity rejection.
                        if(row>=rows || (i!=0 && row<=records[i-2]) || span==0 || span>0x39cc78eau)
                            throw new InvalidDataException("Invalid thin bearing witness");
                        records[i]=row;records[i+1]=span;
                    }
                    return records;
                }
            }catch(Exception error){
                Debug.LogWarning("Using the original bearing contact. "+error.Message);
                return Array.Empty<uint>();
            }
        }
    }
}
