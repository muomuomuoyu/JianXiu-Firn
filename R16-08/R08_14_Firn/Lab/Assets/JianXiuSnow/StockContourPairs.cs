namespace JianXiu.Snow
{
    // The source baker emits the two signed-winding halves of a complete quad in
    // succession. Only untouched main faces can share a display diagonal.
    internal static class StockContourPairs
    {
        internal const int First=1<<27, Second=1<<28;
        internal static void Mark(int[] faces,int words)
        {
            for(int i=0;i+5<words;i+=3)
            {
                int a=faces[i],b=faces[i+1],c=faces[i+2],d=faces[i+5];
                if(faces[i+3]!=c||faces[i+4]!=b||a==d)continue;
                if(((a|b|c|d)&unchecked((int)0xff000000))!=0)continue;
                faces[i]|=First;faces[i+3]|=Second;
                i+=3;
            }
        }
        internal static int PageVertex(int[] faces,int i)
        {
            return ((faces[i]&(First|Second))!=0?faces[i+1]:faces[i])&0xffffff;
        }
    }
}
