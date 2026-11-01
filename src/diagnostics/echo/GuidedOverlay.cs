// Diagnostic EFL overlay for Tizen 6. EFL signatures adapted from
// chris-ritsen/samsung-tv-root, Unlicense (see licenses/ROOT-UNLICENSE).
using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Collections.Concurrent;
internal static class GuidedOverlay {
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int EcoreTaskCallback(IntPtr data);
    private static readonly EcoreTaskCallback QuitCallback = QuitMainLoop;
    private static readonly EcoreTaskCallback RestoreCallback = RestoreState;
    private static readonly EcoreTaskCallback IconCallback = IconTick;
    // Assistant status symbol (listening/thinking/answering/error) bottom right, animated on the main loop.
    static AssistantIcon icon;static readonly System.Diagnostics.Stopwatch iconClock=System.Diagnostics.Stopwatch.StartNew();
    private static int IconTick(IntPtr data){icon?.Tick(iconClock.Elapsed.TotalSeconds);return 1;}
    // Plugin mode: the overlay core of the server draws the symbol.
    public static Action<AssistantIcon.State> Remote;
    public static void ShowState(AssistantIcon.State state){
        if(Remote!=null){Remote(state);return;}
        Queue.Enqueue(()=>{icon?.Set(state,iconClock.Elapsed.TotalSeconds);});ecore_main_loop_thread_safe_call_async(DispatchCallback,IntPtr.Zero);
    }
    [DllImport("libelementary.so.1", CallingConvention = CallingConvention.Cdecl)]
    private static extern int elm_init(int argc, IntPtr argv);

    [DllImport("libelementary.so.1", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr elm_win_add(IntPtr parent, string name, int type);

    [DllImport("libelementary.so.1", CallingConvention = CallingConvention.Cdecl)]
    private static extern void elm_win_alpha_set(IntPtr window, int alpha);

    [DllImport("libelementary.so.1", CallingConvention = CallingConvention.Cdecl)]
    private static extern void elm_win_borderless_set(IntPtr window, int borderless);

    [DllImport("libelementary.so.1", CallingConvention = CallingConvention.Cdecl)]
    private static extern int elm_win_aux_hint_add(IntPtr window, string hint, string value);

    [DllImport("libelementary.so.1", CallingConvention = CallingConvention.Cdecl)]
    private static extern void elm_win_layer_set(IntPtr window, int layer);

    [DllImport("libelementary.so.1", CallingConvention = CallingConvention.Cdecl)]
    private static extern void elm_win_input_rect_set(IntPtr window, int x, int y, int width, int height);

    [DllImport("libelementary.so.1", CallingConvention = CallingConvention.Cdecl)]
    private static extern void elm_win_prop_focus_skip_set(IntPtr window, int skip);

    [DllImport("libcapi-ui-efl-util.so.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern int efl_util_set_notification_window_level(IntPtr window, int level);

    [DllImport("libevas.so.1", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr evas_object_evas_get(IntPtr obj);

    [DllImport("libevas.so.1", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr evas_object_rectangle_add(IntPtr evas);

    [DllImport("libevas.so.1", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr evas_object_text_add(IntPtr evas);

    [DllImport("libevas.so.1", CallingConvention = CallingConvention.Cdecl)]
    private static extern void evas_object_text_font_set(IntPtr obj, string font, int size);

    [DllImport("libevas.so.1", CallingConvention = CallingConvention.Cdecl)]
    private static extern void evas_object_text_text_set(IntPtr obj, string text);

    [DllImport("libevas.so.1", CallingConvention = CallingConvention.Cdecl)]
    private static extern void evas_object_color_set(IntPtr obj, int red, int green, int blue, int alpha);

    [DllImport("libevas.so.1", CallingConvention = CallingConvention.Cdecl)]
    private static extern void evas_object_pass_events_set(IntPtr obj, int passEvents);

    [DllImport("libevas.so.1", CallingConvention = CallingConvention.Cdecl)]
    private static extern void evas_object_move(IntPtr obj, int x, int y);

    [DllImport("libevas.so.1", CallingConvention = CallingConvention.Cdecl)]
    private static extern void evas_object_resize(IntPtr obj, int width, int height);

    [DllImport("libevas.so.1", CallingConvention = CallingConvention.Cdecl)]
    private static extern void evas_object_show(IntPtr obj);

    [DllImport("libevas.so.1", CallingConvention = CallingConvention.Cdecl)]
    private static extern void evas_object_hide(IntPtr obj);

    [DllImport("libecore.so.1", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr ecore_timer_add(double seconds, EcoreTaskCallback callback, IntPtr data);

    [DllImport("libecore.so.1", CallingConvention = CallingConvention.Cdecl)]
    private static extern void ecore_main_loop_begin();

    [DllImport("libecore.so.1", CallingConvention = CallingConvention.Cdecl)]
    private static extern void ecore_main_loop_quit();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ThreadCallback(IntPtr data);
    [DllImport("libecore.so.1",CallingConvention=CallingConvention.Cdecl)]
    private static extern void ecore_main_loop_thread_safe_call_async(ThreadCallback cb,IntPtr data);
    private static readonly ThreadCallback DispatchCallback=Dispatch;
    private static readonly ConcurrentQueue<Action> Queue=new ConcurrentQueue<Action>();
    private static IntPtr window,title,subtitle,box;private static int result=1;private static string failure;
    public static int Run(Func<Action<int>,int> capture){
        Environment.SetEnvironmentVariable("XDG_RUNTIME_DIR","/run/user/5001");Environment.SetEnvironmentVariable("WAYLAND_DISPLAY","wayland-0");
        Environment.SetEnvironmentVariable("ELM_PROFILE","tv");Environment.SetEnvironmentVariable("ELM_DISPLAY","wl");Environment.SetEnvironmentVariable("ELM_ENGINE","wayland_shm");
        Environment.SetEnvironmentVariable("ECORE_EVAS_ENGINE","wayland_shm");Environment.SetEnvironmentVariable("EVAS_WAYLAND_SHM_DISABLE_DMABUF","1");
        try{
            if(elm_init(0,IntPtr.Zero)<=0)throw new Exception("overlay init");
            window=elm_win_add(IntPtr.Zero,"hypertizen-guided-aec-test",12);if(window==IntPtr.Zero)throw new Exception("overlay window");
            elm_win_alpha_set(window,1);elm_win_borderless_set(window,1);elm_win_prop_focus_skip_set(window,1);elm_win_input_rect_set(window,0,0,0,0);
            if(efl_util_set_notification_window_level(window,40)!=0)throw new Exception("overlay notification level");
            elm_win_layer_set(window,900);elm_win_aux_hint_add(window,"wm.comp.win.effect.enable","0");evas_object_resize(window,1920,1080);
            var canvas=evas_object_evas_get(window);if(canvas==IntPtr.Zero)throw new Exception("overlay canvas");
            box=evas_object_rectangle_add(canvas);evas_object_move(box,1010,70);evas_object_resize(box,830,155);evas_object_pass_events_set(box,1);evas_object_show(box);
            title=Text(canvas,1040,95,34);subtitle=Text(canvas,1040,155,22);Set(-1);
            // Quiet (service) mode: no cue box or text, only the assistant symbol when something happens.
            if(Quiet){evas_object_hide(box);evas_object_hide(title);evas_object_hide(subtitle);}
            // Top right corner, like all information cards (user preference: never at the bottom).
            icon=new AssistantIcon(canvas,1835,90,46);
            // 10 fps: every frame repaints the full-screen SHM window in software, which competes with the capture loop.
            ecore_timer_add(0.1,IconCallback,IntPtr.Zero);
            evas_object_pass_events_set(window,1);evas_object_show(window);
            new Thread(()=>{
                try{result=capture(Cue);}catch(Exception e){Console.WriteLine("GUIDED_ERROR "+e.GetType().Name);result=1;}
                Queue.Enqueue(()=>{Set(result==0?3:4);ecore_timer_add(3,QuitCallback,IntPtr.Zero);});ecore_main_loop_thread_safe_call_async(DispatchCallback,IntPtr.Zero);
            }){IsBackground=true}.Start();
            ecore_main_loop_begin();return result;
        }catch(Exception e){Console.WriteLine("OVERLAY_ERROR "+e.GetType().Name+" "+e.Message);return 1;}
        finally{if(window!=IntPtr.Zero)evas_object_hide(window);}
    }
    private static IntPtr Text(IntPtr canvas,int x,int y,int size){var obj=evas_object_text_add(canvas);if(obj==IntPtr.Zero)throw new Exception("overlay text");evas_object_text_font_set(obj,"Sans",size);evas_object_color_set(obj,255,255,255,255);evas_object_move(obj,x,y);evas_object_pass_events_set(obj,1);evas_object_show(obj);return obj;}
    // Optional phrase to say during the speech phase (HT_SPEAK_PROMPT); "NICHTS" marks a no-speech run.
    static readonly string Prompt=ValidPrompt(Environment.GetEnvironmentVariable("HT_SPEAK_PROMPT"));
    static string ValidPrompt(string p){
        if(string.IsNullOrEmpty(p))return null;
        if(p.Length>48||!System.Text.RegularExpressions.Regex.IsMatch(p,"^[A-Za-z0-9ÄÖÜäöüß ,.?!-]+$"))throw new Exception("speak prompt not allowed");
        return p;
    }
    static bool Silent=>Prompt=="NICHTS";
    // Wake word hit banner: shown for 1.5 s without blocking the capture thread, then the current cue returns.
    static int current=-1,hitSerial;
    public static void ShowHit(string score,bool listening=false){
        if(Quiet)return;
        Queue.Enqueue(()=>{
            hitSerial++;
            evas_object_text_text_set(title,listening?"ERKANNT \u2013 JETZT FRAGE STELLEN":"ERKANNT: \u00bb"+(Prompt!=null&&!Silent?Prompt:"Okay Nabu")+"\u00ab");
            evas_object_text_text_set(subtitle,listening?"8 Sekunden: Frage an Home Assistant (Score "+score+")":"Wake Word auf dem TV erkannt (Score "+score+")");
            evas_object_color_set(box,0,70,160,245);ecore_timer_add(listening?8:1.5,RestoreCallback,(IntPtr)hitSerial);
        });
        ecore_main_loop_thread_safe_call_async(DispatchCallback,IntPtr.Zero);
    }
    private static int RestoreState(IntPtr serial){if((int)serial==hitSerial&&current>=0&&current<3)Set(current);return 0;}
    public static bool Quiet;
    // For the camera test: runs an action on the EFL main loop (player display calls) and exposes the window.
    public static IntPtr Window=>window;
    public static void Invoke(Action action){Queue.Enqueue(action);ecore_main_loop_thread_safe_call_async(DispatchCallback,IntPtr.Zero);}
    private static void Set(int state){
        current=state;if(Quiet)return;
        string heading=state==-1?"TEST WIRD VORBEREITET":state==0?"BITTE STILL BLEIBEN":state==1?(Silent?"NICHTS SAGEN":"JETZT SPRECHEN"):state==2?"JETZT WIEDER STILL SEIN":state==3?"TEST BEENDET":"TEST ABGEBROCHEN";
        string next=Prompt==null?"":Silent?" Gleich: nichts sagen.":" Gleich sagen: \u00bb"+Prompt+"\u00ab";
        string detail=state==-1?"Bitte noch nicht sprechen."+next:state==0?"8 Sekunden: Fernsehton wird gemessen."+next:state==1?(Silent?"Diesmal bitte nichts sagen.":Prompt!=null?"Sage: \u00bb"+Prompt+"\u00ab":"8 Sekunden: Sprich normal einen Satz."):state==2?"4 Sekunden: Bitte nicht mehr sprechen.":state==3?"Nicht weiter sprechen. Danke!":"Bitte nicht weiter sprechen.";
        bool green=state==1&&!Silent;
        evas_object_text_text_set(title,heading);evas_object_text_text_set(subtitle,detail);evas_object_color_set(box,green?0:15,green?105:55,green?45:95,245);
    }
    // Non-blocking cue for the live loop; the guided test keeps the acknowledged Cue.
    public static void Post(int state){Queue.Enqueue(()=>Set(state));ecore_main_loop_thread_safe_call_async(DispatchCallback,IntPtr.Zero);}
    private static void Cue(int state){
        var done=new ManualResetEventSlim(false);
        Queue.Enqueue(()=>{try{Set(state);}catch(Exception e){failure=e.GetType().Name;}finally{done.Set();}});
        ecore_main_loop_thread_safe_call_async(DispatchCallback,IntPtr.Zero);
        // Do not dispose a timed-out event while a pending native callback may still use it.
        if(!done.Wait(1000))throw new Exception("overlay cue timeout");if(failure!=null)throw new Exception("overlay cue failed "+failure);
    }
    private static void Dispatch(IntPtr data){while(Queue.TryDequeue(out var action)){try{action();}catch(Exception e){failure=e.GetType().Name;Console.WriteLine("OVERLAY_CALLBACK_ERROR "+failure);ecore_main_loop_quit();}}}
    private static int QuitMainLoop(IntPtr data){ecore_main_loop_quit();return 0;}
}
