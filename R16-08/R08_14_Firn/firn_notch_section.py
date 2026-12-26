from firn_projection import *
def main():
 for phase in ('first','deep'):
    d=np.load(B/'temp'/('notch-'+phase+'.npz'))
    loc=d['nodes'];xyz=loc[:,:3].view('f4')
    ids=d['ids'][:len(loc)];v=d['field'][:len(loc)]
    print(phase)
    for dx in [-16,-8,-4,0,3,6,9,12,16,20,24]:
        i=np.flatnonzero((abs(xyz[:,0]-7.485-dx*.0075)<.00025)&(abs(xyz[:,2]+3.81)<.061))
        j=i[np.argsort(xyz[i,2])]
        if not len(j):continue
        print('X',round(7.485+dx*.0075,4),'idx',ids[j[8]],'bits',hex(int(loc[j[8],3])),flush=True)
        for tag,h in [('bed',xyz[j,1]-8.6),('top',v[j,1]-8.6),('snow',v[j,7])]:
            print(tag,' '.join('%4.1f'%n for n in (1000*h)))
 if '-v' in sys.argv:
    for pts,faces in supports():
        hit=np.abs(pts-np.array([7.508,8.61,-3.80]))
        if (hit.max(1)<.06).any() or (hit[:,1:].max(1)<.02).any():
            print('object',len(pts),np.round(pts.min(0),4),np.round(pts.max(0),4),np.round(pts[hit[:,1:].max(1)<.025][:3],4))
if __name__=='__main__':main()