using UnityEngine;
using UnityEngine.InputSystem;

namespace JianXiu.Snow104
{
    // Optical zoom keeps the camera outside the building at all magnifications.
    internal sealed class Detail104
    {
        readonly Inspection104 v;
        readonly Dynamic104 d;
        readonly LiveSurface104 surface;
        Camera Eye=>v.eye;
        int revision=-1;
        float zoom=1;
        bool marked,miss,dragging;
        Vector3 point;
        string reading;
        Font font;
        GUIStyle label,button;
        public Detail104(Inspection104 view,Dynamic104 live,LiveSurface104 mesh){
            v=view;d=live;surface=mesh;
            font=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei UI","Microsoft YaHei","SimHei"},16);
        }
        public void Dispose(){if(font)Object.Destroy(font);}
        public void ClearReading(){marked=miss=false;}
        public void Reset(){revision=v.viewRevision;zoom=1;marked=miss=dragging=false;}
        Vector2 Center=>new Vector2(Eye.pixelWidth*.5f,Eye.pixelHeight*.5f);
        public void Zoom(float multiplier,Vector2 at){
            if(revision!=v.viewRevision)Reset();
            var c=Eye;var t=c.transform;
            var depth=Mathf.Max(.2f,Vector3.Dot(v.focus-t.position,t.forward));
            Vector3 screen=new Vector3(at.x,at.y,depth);
            var before=c.ScreenToWorldPoint(screen);
            zoom=Mathf.Clamp(zoom*multiplier,.55f,32);
            if(c.orthographic)c.orthographicSize=(v.mode==1?9.95f:1.8f)/zoom;
            else c.fieldOfView=2*Mathf.Rad2Deg*Mathf.Atan(Mathf.Tan(17*Mathf.Deg2Rad)/zoom);
            var shift=before-c.ScreenToWorldPoint(screen);
            t.position+=shift;v.focus+=shift;
        }
        public bool Measure(Vector2 pixel,bool center){
            if(revision!=v.viewRevision)Reset();
            marked=false;miss=true;
            if(Eye.orthographic||!v.covered)return false;
            var ray=Eye.ScreenPointToRay(pixel);
            if(!surface.Probe(ray,out var hit))return false;
            point=ray.GetPoint(hit.x);marked=true;miss=false;
            reading=$"{(hit.z>0?"迎风单层":"垂直雪厚")}  {hit.y*1000:F2} mm    ·    {d.data[0]:F1} s";
            if(center){
                v.focus=point;
                Eye.transform.LookAt(point,Eye.transform.up);
                Zoom(2,Center);
            }
            Debug.Log($"104 probe {v.mode+1} tri {hit.w:F0} at {point:F4} {reading} zoom {zoom:F2}");
            return true;
        }
        public void Input(bool hud){
            if(revision!=v.viewRevision)Reset();
            var k=Keyboard.current;
            if(k!=null){
                if(k.digit0Key.wasPressedThisFrame||k.numpad0Key.wasPressedThisFrame){v.Select(v.mode);Reset();}
                if(k.equalsKey.wasPressedThisFrame||k.numpadPlusKey.wasPressedThisFrame)Zoom(1.5f,Center);
                if(k.minusKey.wasPressedThisFrame||k.numpadMinusKey.wasPressedThisFrame)Zoom(1/1.5f,Center);
                if(k.mKey.wasPressedThisFrame)Measure(Center,false);
            }
            var m=Mouse.current;if(m==null)return;
            var pos=m.position.ReadValue();var delta=m.delta.ReadValue();
            if(pos.x<0||pos.y<0||pos.x>Screen.width||pos.y>Screen.height)return;
            if(m.leftButton.wasReleasedThisFrame)dragging=false;
            if(hud&&pos.y<76&&pos.x<990)return;
            float ticks=m.scroll.ReadValue().y;
            if(Mathf.Abs(ticks)>.00001f){
                float steps=Mathf.Abs(ticks)>10?ticks/120:ticks;
                Zoom(Mathf.Pow(1.28f,Mathf.Clamp(steps,-4,4)),pos);
            }
            if(m.rightButton.wasPressedThisFrame)Measure(pos,false);
            if(m.leftButton.wasPressedThisFrame){
                dragging=true;
                if(m.clickCount.ReadValue()==2)Measure(pos,true);
            }
            var c=Eye;var t=c.transform;
            if(m.middleButton.isPressed||(dragging&&m.leftButton.isPressed&&(c.orthographic||(k!=null&&k.shiftKey.isPressed)))){
                float scale=2*(c.orthographic?c.orthographicSize:Vector3.Distance(v.focus,t.position)*Mathf.Tan(c.fieldOfView*.5f*Mathf.Deg2Rad))/c.pixelHeight;
                Vector3 shift=-(t.right*delta.x+t.up*delta.y)*scale;
                t.position+=shift;v.focus+=shift;
            }else if(dragging&&m.leftButton.isPressed){
                float speed=.18f/Mathf.Sqrt(zoom);
                t.RotateAround(v.focus,Vector3.up,delta.x*speed);
                t.RotateAround(v.focus,t.right,-delta.y*speed);
            }
        }
        public void Gui(){
            if(label==null){
                label=new GUIStyle(GUI.skin.label){font=font,fontSize=16,alignment=TextAnchor.MiddleLeft,normal={textColor=Color.white}};
                button=new GUIStyle(GUI.skin.button){font=font,fontSize=16};
            }
            float y=Screen.height-62;
            GUI.Box(new Rect(14,y,Mathf.Min(966,Screen.width-28),50),GUIContent.none);
            GUI.Label(new Rect(27,y+6,75,36),$"{zoom:F2}×",label);
            if(GUI.Button(new Rect(100,y+7,68,36),"放大 +",button))Zoom(1.5f,Center);
            if(GUI.Button(new Rect(173,y+7,68,36),"缩小 -",button))Zoom(1/1.5f,Center);
            if(GUI.Button(new Rect(246,y+7,76,36),"复位 0",button)){v.Select(v.mode);Reset();}
            if(GUI.Button(new Rect(327,y+7,76,36),d.paused?"继续":"暂停",button))d.Pause(!d.paused);
            if(GUI.Button(new Rect(408,y+7,103,36),"中心测厚 M",button))Measure(Center,false);
            GUI.Label(new Rect(529,y+5,440,39),miss?"未命中积雪承托面，请切回有雪的三维视图再试":Eye.orthographic?"滚轮缩放    拖动平移    1 返回整栋":"滚轮定点缩放    中键平移    双击拉近    右键测厚",label);
            if(!marked||Eye.orthographic||!v.covered)return;
            var pt=Eye.WorldToScreenPoint(point);pt.y=Screen.height-pt.y;
            if(pt.z<=0||pt.x<0||pt.x>Screen.width||pt.y<0||pt.y>Screen.height)return;
            var save=GUI.color;GUI.color=Color.yellow;
            GUI.DrawTexture(new Rect(pt.x-8,pt.y-1,16,2),Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(pt.x-1,pt.y-8,2,16),Texture2D.whiteTexture);
            GUI.color=save;
            var rect=new Rect(Mathf.Clamp(pt.x+13,10,Screen.width-303),Mathf.Clamp(pt.y-42,5,Screen.height-105),290,36);
            GUI.Box(rect,GUIContent.none);rect.x+=12;GUI.Label(rect,reading,label);
        }
    }
}