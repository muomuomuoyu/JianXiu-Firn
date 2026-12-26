using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Unity.Collections;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TianJian.BlizzardV02.Editor
{
    // The caller advances Play Mode by one simulation frame, then requests one game-camera image and audio block.
    internal sealed class PassFilmWriter : IDisposable
    {
        readonly string output,videoTemp,waveTemp;
        readonly Camera camera;
        readonly bool cameraWasEnabled;
        readonly RenderTexture previousTarget;
        readonly float previousCaptureStep;
        readonly int sampleRate,channels;
        readonly StringBuilder encoderErrors=new StringBuilder();
        RenderTexture target;
        Texture2D reader;
        byte[] rgb,pcm;
        NativeArray<float> samples;
        BinaryWriter wave;
        Process encoder;
        Stream pipe;
        int frames,audioFrames;
        float peak;
        bool recording,disposed,failed;

        public PassFilmWriter(string stem,Camera view,int width,int height,int fps)
        {
            if(!view || width<2 || height<2 || (width&1)!=0 || (height&1)!=0 || fps<=0)
                throw new ArgumentException("PassFilmWriter requires a live camera, even frame dimensions and a positive frame rate.");
            camera=view; previousTarget=view.targetTexture; cameraWasEnabled=view.enabled;
            previousCaptureStep=Time.captureDeltaTime;
            output=Path.GetFullPath(stem);
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            string nonce=Guid.NewGuid().ToString("N");
            videoTemp=output+"."+nonce+".mp4"; waveTemp=output+"."+nonce+".wav";
            sampleRate=AudioSettings.outputSampleRate;
            channels=ChannelCount(AudioSettings.speakerMode);
            try
            {
                Time.captureDeltaTime=1f/fps;
                // Keep Camera.main and the listener available to the wind and discharge systems.
                camera.enabled=true;
                target=new RenderTexture(width,height,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB)
                    {name="Pass film camera output",antiAliasing=1};
                if(!target.Create()) throw new IOException("Unable to create the requested recording RenderTexture.");
                camera.targetTexture=target;
                reader=new Texture2D(width,height,TextureFormat.RGB24,false,false);
                rgb=new byte[checked(width*height*3)];
                string binary=Environment.GetEnvironmentVariable("TJ_FFMPEG");
                if(string.IsNullOrWhiteSpace(binary)) binary="ffmpeg";
                string arguments=string.Format(CultureInfo.InvariantCulture,
                    "-hide_banner -loglevel warning -y -f rawvideo -pixel_format rgb24 -video_size {0}x{1} -framerate {2} -i pipe:0 -an -vf vflip -c:v libx264 -preset veryfast -crf 16 -pix_fmt yuv420p -movflags +faststart \"{3}\"",
                    width,height,fps,videoTemp);
                var start=new ProcessStartInfo(binary,arguments) { UseShellExecute=false,CreateNoWindow=true,
                    RedirectStandardInput=true,RedirectStandardError=true };
                encoder=new Process {StartInfo=start};
                encoder.ErrorDataReceived+=(sender,e)=>{
                    if(string.IsNullOrEmpty(e.Data)) return;
                    lock(encoderErrors)
                    {
                        encoderErrors.AppendLine(e.Data);
                        if(encoderErrors.Length>16000) encoderErrors.Remove(0,encoderErrors.Length-12000);
                    }
                };
                if(!encoder.Start()) throw new IOException("FFmpeg did not start: "+binary);
                encoder.BeginErrorReadLine();
                pipe=encoder.StandardInput.BaseStream;
                if(sampleRate<=0 || !AudioRenderer.Start()) throw new IOException("Unity could not start offline audio recording. Check the project's Audio settings.");
                recording=true;
                wave=new BinaryWriter(new FileStream(waveTemp,FileMode.CreateNew,FileAccess.Write,FileShare.Read));
                WriteHeader(0);
            }
            catch { failed=true; Dispose(); throw; }
        }
        static int ChannelCount(AudioSpeakerMode mode)
        {
            switch(mode)
            {
                case AudioSpeakerMode.Mono: return 1;
                case AudioSpeakerMode.Quad: return 4;
                case AudioSpeakerMode.Surround: return 5;
                case AudioSpeakerMode.Mode5point1: return 6;
                case AudioSpeakerMode.Mode7point1: return 8;
                default: return 2;
            }
        }
        void WriteHeader(int bytes)
        {
            wave.BaseStream.Position=0;
            wave.Write(Encoding.ASCII.GetBytes("RIFF")); wave.Write(36+bytes);
            wave.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); wave.Write(16); wave.Write((short)1);
            wave.Write((short)channels); wave.Write(sampleRate); wave.Write(sampleRate*channels*2);
            wave.Write((short)(channels*2)); wave.Write((short)16);
            wave.Write(Encoding.ASCII.GetBytes("data")); wave.Write(bytes);
        }
        public void Capture()
        {
            if(disposed || failed) throw new InvalidOperationException("The recording is closed.");
            try
            {
                if(encoder.HasExited) throw new IOException("FFmpeg exited before receiving all frames. "+ErrorTail());
                var active=RenderTexture.active;
                try
                {
                    camera.Render(); RenderTexture.active=target;
                    reader.ReadPixels(new Rect(0,0,target.width,target.height),0,0,false);
                    reader.GetRawTextureData<byte>().CopyTo(rgb);
                }
                finally { RenderTexture.active=active; }
                pipe.Write(rgb,0,rgb.Length);
                int count=AudioRenderer.GetSampleCountForCaptureFrame();
                if(count>0)
                {
                    int values=count*channels;
                    if(!samples.IsCreated || samples.Length!=values)
                    {
                        if(samples.IsCreated) samples.Dispose();
                        samples=new NativeArray<float>(values,Allocator.Persistent,NativeArrayOptions.UninitializedMemory);
                    }
                    if(!AudioRenderer.Render(samples)) throw new IOException("Unity declined an offline audio render block.");
                    if(pcm==null || pcm.Length<values*2) pcm=new byte[values*2];
                    for(int i=0;i<values;i++)
                    {
                        float value=samples[i]; peak=Mathf.Max(peak,Mathf.Abs(value));
                        short q=(short)Mathf.RoundToInt(Mathf.Clamp(value,-1,1)*32767f);
                        pcm[2*i]=(byte)(q&255); pcm[2*i+1]=(byte)((q>>8)&255);
                    }
                    wave.Write(pcm,0,values*2); audioFrames+=count;
                }
                frames++;
            }
            catch(Exception e)
            {
                failed=true;
                throw new IOException("Pass capture failed at frame "+frames+" for "+output+". "+ErrorTail(),e);
            }
        }
        string ErrorTail() { lock(encoderErrors) return encoderErrors.ToString(); }
        static void Publish(string temporary,string finalPath)
        {
            if(File.Exists(finalPath)) File.Replace(temporary,finalPath,null);
            else File.Move(temporary,finalPath);
        }
        public void Dispose()
        {
            if(disposed) return;
            disposed=true;
            if(camera) { camera.targetTexture=previousTarget; camera.enabled=cameraWasEnabled; }
            if(recording) AudioRenderer.Stop();
            Time.captureDeltaTime=previousCaptureStep;
            try
            {
                if(wave!=null) WriteHeader(checked(audioFrames*channels*2));
            }
            finally
            {
                wave?.Dispose();
                if(samples.IsCreated) samples.Dispose();
                if(reader) Object.DestroyImmediate(reader);
                if(target) { target.Release(); Object.DestroyImmediate(target); }
            }
            try
            {
                pipe?.Close();
                if(pipe!=null)
                {
                    if(!encoder.WaitForExit(20000))
                    {
                        encoder.Kill(); throw new IOException("FFmpeg timed out while finishing "+output);
                    }
                    encoder.WaitForExit();
                    if(!failed && encoder.ExitCode!=0)
                        throw new IOException("FFmpeg exit "+encoder.ExitCode+" for "+output+". "+ErrorTail());
                }
                if(failed) return;
                if(frames==0 || audioFrames==0) throw new IOException("Empty game image or Unity mixer stream for "+output);
                Publish(videoTemp,output+".mp4"); Publish(waveTemp,output+".wav");
                UnityEngine.Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "Pass film {0}: {1} game frames, {2} audio frames at {3} Hz/{4}ch, mixer peak {5:F5}",
                    Path.GetFileName(output),frames,audioFrames,sampleRate,channels,peak));
            }
            finally
            {
                encoder?.Dispose();
                if(File.Exists(videoTemp)) File.Delete(videoTemp);
                if(File.Exists(waveTemp)) File.Delete(waveTemp);
            }
        }
    }
}
