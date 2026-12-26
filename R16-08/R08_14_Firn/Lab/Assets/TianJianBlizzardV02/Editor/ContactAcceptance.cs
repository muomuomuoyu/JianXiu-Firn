using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TianJian.BlizzardV02.EditorTools
{
    // Explicit editor acceptance entry point. Run after the stills and before loading the baseline scene.
    public static class ContactAcceptance
    {
        public static IEnumerator Measure(Action<string,object> record)
        {
            if(!Application.isPlaying || SceneManager.GetActiveScene().name!="MountainPass")
                throw new InvalidOperationException("Contact acceptance requires MountainPass in Play Mode.");
            var walker=UnityEngine.Object.FindFirstObjectByType<BlizzardTestWalker>();
            var manager=WeatherManager.Active;
            var surface=manager.GetComponent<SnowSurfaceSystem>();
            var powder=manager.transform.Find("Airborne snow field/Contact powder").GetComponent<ParticleSystem>();
            var originalPosition=walker.transform.position;
            var originalRotation=walker.transform.rotation;
            var originalFocus=manager.focus;
            int quality=manager.quality;
            bool external=walker.ExternalControl, paused=surface.pauseRecovery;
            float previousStep=Time.captureDeltaTime;
            var wet=manager.Profile;
            float originalThickness=wet.thickness, originalFoot=wet.footprintDepth, originalCover=manager.Accumulation;
            walker.ExternalControl=true;
            // Unrendered batch runs can exceed 2000 updates/s. A common 60 Hz simulation
            // step keeps sub-millimetre deltas above CharacterController.minMoveDistance.
            Time.captureDeltaTime=1f/60f;
            manager.quality=2; manager.focus=walker.transform;
            wet.thickness=.11f; wet.footprintDepth=.067f; manager.SetAccumulation(.87f); surface.pauseRecovery=true;
            try
            {
                var totals=new GaitResult[2];
                for(int trial=0;trial<2;trial++)
                {
                    bool run=trial==1;
                    string key=run?"powder_run_":"powder_walk_";
                    walker.Drive(Vector2.zero);
                    Warp(walker,new Vector3(1f,.04f,-13.6f),Quaternion.identity);
                    yield return new WaitForSeconds(.65f);
                    surface.ClearState();
                    powder.Clear(false);
                    int contacts=walker.LeftCount+walker.RightCount;
                    int particles=0,frames=0;
                    var observedSeeds=new HashSet<uint>();
                    var buffer=new ParticleSystem.Particle[powder.main.maxParticles];
                    float start=Time.time;
                    var from=walker.transform.position;
                    walker.Drive(Vector2.up,run);
                    // Clear only the dedicated contact-powder pool after every observation, so each
                    // particle is counted once even on frames when multiple soles submit contacts.
                    // No emission rates, lifetimes, or simulation speeds are altered.
                    while(walker.transform.position.z-from.z<7.5f && Time.time-start<8f)
                    {
                        yield return null;
                        int alive=powder.GetParticles(buffer);
                        particles+=alive;
                        for(int p=0;p<alive;p++) observedSeeds.Add(buffer[p].randomSeed);
                        powder.Clear(false);
                        frames++;
                    }
                    var result=new GaitResult
                    {
                        particles=particles, contacts=walker.LeftCount+walker.RightCount-contacts,
                        seconds=Time.time-start, metres=Vector3.Distance(walker.transform.position,from)
                    };
                    walker.Drive(Vector2.zero);
                    totals[trial]=result;
                    record(key+"particles",result.particles);
                    record(key+"distinct_particle_seeds",observedSeeds.Count);
                    record(key+"successful_sole_contacts",result.contacts);
                    record(key+"seconds",result.seconds);
                    record(key+"metres",result.metres);
                    record(key+"observed_frames",frames);
                    record(key+"particles_per_contact",result.PerContact);
                    record(key+"particles_per_second",result.PerSecond);
                }
                bool comparable=totals[0].metres>=7.48f && totals[1].metres>=7.48f &&
                                totals[0].contacts>0 && totals[1].contacts>0 && totals[0].particles>0;
                record("powder_both_routes_completed",comparable);
                record("powder_simulation_step_seconds",Time.captureDeltaTime);
                record("powder_run_per_second_above_walk",comparable && totals[1].PerSecond>totals[0].PerSecond);
                record("powder_run_per_contact_above_walk",comparable && totals[1].PerContact>totals[0].PerContact);
                walker.Drive(Vector2.zero);
                yield return new WaitForSeconds(.4f);
                MeasureStairs(walker,surface,record);
            }
            finally
            {
                walker.Drive(Vector2.zero);
                surface.ClearState(); powder.Clear(false);
                Warp(walker,originalPosition,originalRotation);
                walker.ExternalControl=external; surface.pauseRecovery=paused;
                Time.captureDeltaTime=previousStep;
                manager.focus=originalFocus; manager.quality=quality;
                manager.SetAccumulation(originalCover); wet.thickness=originalThickness; wet.footprintDepth=originalFoot;
            }
        }

        struct GaitResult
        {
            public int particles,contacts;
            public float seconds,metres;
            public float PerSecond => seconds>0 ? particles/seconds : 0;
            public float PerContact => contacts>0 ? (float)particles/contacts : 0;
        }
        static void Warp(BlizzardTestWalker walker,Vector3 position,Quaternion rotation)
        {
            var controller=walker.GetComponent<CharacterController>();
            controller.enabled=false;
            walker.transform.SetPositionAndRotation(position,rotation);
            controller.enabled=true;
            foreach(var emitter in walker.GetComponentsInChildren<SnowInteractionEmitter>()) emitter.Release();
            Physics.SyncTransforms();
        }

        static void MeasureStairs(BlizzardTestWalker walker,SnowSurfaceSystem surface,Action<string,object> record)
        {
            var lower=GameObject.Find("Granite tread 3").GetComponent<Collider>();
            var upper=GameObject.Find("Granite tread 4").GetComponent<Collider>();
            var sole=walker.transform.Find("Left sole").GetComponent<SnowInteractionEmitter>();
            var localPosition=sole.transform.localPosition;
            var localRotation=sole.transform.localRotation;
            GameObject stacked=null;
            try
            {
                surface.ClearState();
                float seam=(upper.bounds.min.z+lower.bounds.max.z)*.5f;
                var a=Top(upper,new Vector3(.82f,0,seam+.048f));
                var b=Top(lower,new Vector3(.82f,0,seam-.055f));
                // The lower query is within projected shoe length and across the tread edge.
                ObservePair("treads",sole,surface,a,b,record);

                // Two real colliders under one receiver. Query the exact same XZ at distinct physical
                // elevations, with overhead suppression off for this diagnostic to keep both testable.
                stacked=new GameObject("Acceptance - stacked sole supports");
                stacked.transform.position=new Vector3(2.6f,0,-5);
                var lo=stacked.AddComponent<BoxCollider>(); lo.size=new Vector3(.72f,.09f,.72f); lo.center=Vector3.up*.29f;
                var hi=stacked.AddComponent<BoxCollider>(); hi.size=lo.size; hi.center=Vector3.up*.87f;
                var shared=stacked.AddComponent<SnowReceiver>();
                shared.kind=SnowReceiverKind.Stone; shared.testOverhead=false;
                Physics.SyncTransforms();
                var testXZ=stacked.transform.position;
                surface.ClearState();
                var top=Top(hi,testXZ); var bottom=Top(lo,testXZ);
                ObservePair("shared_receiver_stacked",sole,surface,top,bottom,record);
                record("shared_receiver_lower_control_stamp",Plant(sole,bottom));
                record("shared_receiver_lower_control_depression",surface.SampleState(shared,bottom.point).x);
            }
            finally
            {
                sole.transform.SetLocalPositionAndRotation(localPosition,localRotation);
                sole.Release();
                if(stacked) UnityEngine.Object.Destroy(stacked);
            }
        }
        static RaycastHit Top(Collider solid,Vector3 xz)
        {
            var origin=new Vector3(xz.x,solid.bounds.max.y+.15f,xz.z);
            if(!solid.Raycast(new Ray(origin,Vector3.down),out var hit,.30f))
                throw new InvalidOperationException("No physical support at "+solid.name+" "+xz);
            return hit;
        }
        static bool Plant(SnowInteractionEmitter sole,RaycastHit hit)
        {
            sole.Release();
            sole.transform.SetPositionAndRotation(hit.point+Vector3.up*.012f,Quaternion.identity);
            return sole.Sample(true,.83f);
        }
        static void ObservePair(string key,SnowInteractionEmitter sole,SnowSurfaceSystem surface,
                                RaycastHit touched,RaycastHit witness,Action<string,object> record)
        {
            var a=SnowReceiver.For(touched.collider); var b=SnowReceiver.For(witness.collider);
            bool marked=Plant(sole,touched);
            float here=surface.SampleState(a,touched.point).x, other=surface.SampleState(b,witness.point).x;
            record(key+"_touched_y",touched.point.y); record(key+"_witness_y",witness.point.y);
            record(key+"_xz_gap_m",Vector2.Distance(new Vector2(touched.point.x,touched.point.z),new Vector2(witness.point.x,witness.point.z)));
            record(key+"_same_receiver",a==b);
            record(key+"_sole_accepted",marked);
            record(key+"_touched_depression",here); record(key+"_witness_depression",other);
            record(key+"_isolated",marked && here>.01f && other<=0);
        }
    }
}
