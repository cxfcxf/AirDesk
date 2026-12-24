// AirDesk changes to UxPlay 1.74 (GPL-3.0). Original source is in uxplay.tar.gz.
// Send lifecycle status over the child's stderr and exit on controller pipe closure.
const fs=require('fs'), file='uxplay/uxplay.cpp';
if(!fs.existsSync('uxplay.cpp.orig'))fs.copyFileSync(file,'uxplay.cpp.orig')
let s=fs.readFileSync('uxplay.cpp.orig','utf8');
function replace(old,v){if(!s.includes(old))throw Error(old);s=s.replace(old,v)}
replace('static GMainLoop *gmainloop = NULL;',String.raw`static GMainLoop *gmainloop = NULL;
static gint airdesk_video = 0;
static gint airdesk_audio_until = 0;
static const char *airdesk_token = getenv("AIRDESK_TOKEN");
static void airdesk_clear_media() {
    g_atomic_int_set(&airdesk_video, 0);
    g_atomic_int_set(&airdesk_audio_until, 0);
}
// The GLib main thread serializes stream state from the audio and video threads.
static void airdesk_report_media() {
    static int previous = 0;
    const gint64 now = g_get_monotonic_time() / G_USEC_PER_SEC;
    const int state = g_atomic_int_get(&airdesk_video) ? 2 :
        (g_atomic_int_get(&airdesk_audio_until) > now ? 1 : 0);
    if (airdesk_token && previous != state) {
        previous = state;
        fprintf(stderr,"%s %s\n",airdesk_token,state == 2 ? "VIDEO" : (state ? "AUDIO" : "IDLE"));
        fflush(stderr);
    }
}
static gboolean airdesk_poll(gpointer data) {
    airdesk_report_media();
    DWORD count = 0;
    if (!PeekNamedPipe(GetStdHandle(STD_INPUT_HANDLE), NULL, 0, NULL, &count, NULL) || count) {
        relaunch_video = false;
        g_main_loop_quit((GMainLoop *) data);
    }
    return G_SOURCE_CONTINUE;
}`)
replace('    g_main_loop_run(loop);',`    guint controller = airdesk_token ? g_timeout_add(150, airdesk_poll, loop) : 0;
    g_main_loop_run(loop);
    if (controller) {
        g_source_remove(controller);
        airdesk_clear_media();
        airdesk_report_media();
    }`)
replace('    reconnect:',String.raw`    if (airdesk_token) {
        fprintf(stderr, "%s READY %u\n", airdesk_token, (unsigned)airplay_port);
        fflush(stderr);
    }
    reconnect:`)
replace('    if (open_connections == 0) {','    if (open_connections == 0) {\n        airdesk_clear_media();')
replace('    if (dump_video) {\n        dump_video_to_file','    if (use_video && data->data_len > 0) g_atomic_int_set(&airdesk_video,1);\n    if (dump_video) {\n        dump_video_to_file')
replace('    if (dump_audio) {\n        dump_audio_to_file','    if (use_audio && data->data_len > 0) g_atomic_int_set(&airdesk_audio_until, (gint)(g_get_monotonic_time() / G_USEC_PER_SEC) + 3);\n    if (dump_audio) {\n        dump_audio_to_file')
replace('void audio_stop_coverart_rendering(void *cls) {','void audio_stop_coverart_rendering(void *cls) {\n    g_atomic_int_set(&airdesk_audio_until, 0);')
replace('        config_file = find_uxplay_config_file();','        if (!airdesk_token) config_file = find_uxplay_config_file();')
fs.writeFileSync(file,s);

// Wait for the 250ms select loop before closing its Windows socket handles.
// Bind discovery to the LAN chosen by the controller.
const mdns='uxplay/lib/mdnsd/mdnsd.c';
if(!fs.existsSync('mdnsd.c.orig'))fs.copyFileSync(mdns,'mdnsd.c.orig');
s=fs.readFileSync('mdnsd.c.orig','utf8');
replace('    mdnsd->ipv4_addr = mdns_get_default_ipv4();',`    mdnsd->ipv4_addr = mdns_get_default_ipv4();
    const char *lan = getenv("AIRDESK_IPV4");
    if (lan && *lan) inet_pton(AF_INET, lan, &mdnsd->ipv4_addr);`)
const join='    if (thread) {\n        THREAD_JOIN(thread);\n    }';
replace(join,'');
replace('    if (fd4 != -1) {\n        CLOSESOCKET(fd4);',join+'\n    if (fd4 != -1) {\n        CLOSESOCKET(fd4);');
fs.writeFileSync(mdns,s);
