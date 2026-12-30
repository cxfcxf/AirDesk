// AirDesk changes to UxPlay 1.74 (GPL-3.0). Original source is in uxplay.tar.gz.
// Send lifecycle status over the child's stderr and exit on controller pipe closure.
const fs=require('fs'), file='uxplay/uxplay.cpp';
if(!fs.existsSync('uxplay.cpp.orig'))fs.copyFileSync(file,'uxplay.cpp.orig')
let s=fs.readFileSync('uxplay.cpp.orig','utf8');
function replace(old,v){if(!s.includes(old))throw Error(old);s=s.replace(old,v)}
replace('static uint64_t remote_clock_offset = 0;',`#include "../PlaybackClock.h"
static PlaybackClock playback_clock;`);
s=s.replaceAll('remote_clock_offset = 0;', 'playback_clock.reset();');
const initialOffset = `        if (!remote_clock_offset) {
            uint64_t local_time = (data->ntp_time_local ? data->ntp_time_local : get_local_time());
            remote_clock_offset = local_time - data->ntp_time_remote;
        }`;
replace(initialOffset + '\n        data->ntp_time_remote = data->ntp_time_remote + remote_clock_offset;',
        `        data->ntp_time_remote = playback_clock.audio(data->ntp_time_remote, data->ntp_time_local, get_local_time());`);
replace(initialOffset + `
        int count = 0;
        uint64_t pts_mismatch = 0;
        do {
            data->ntp_time_remote = data->ntp_time_remote + remote_clock_offset;
            pts_mismatch = video_renderer_render_buffer(data->data, &(data->data_len), &(data->nal_count), &(data->ntp_time_remote));
            if (pts_mismatch) {
                LOGI("adjust timestamps by %8.6f secs", (double) pts_mismatch / SECOND_IN_NSECS);
                remote_clock_offset += pts_mismatch;
            }
            count++;
        } while (pts_mismatch && count < 10);`,
        `        uint64_t pts = playback_clock.video(data->ntp_time_remote, data->ntp_time_local, get_local_time());
        uint64_t before_start = video_renderer_render_buffer(data->data, &data->data_len, &data->nal_count, &pts);
        if (before_start) {
            // A new pipeline cannot represent negative running time.
            pts += before_start;
            video_renderer_render_buffer(data->data, &data->data_len, &data->nal_count, &pts);
        }`);
if(s.includes('remote_clock_offset'))throw Error('Unconverted playback clock reference');
replace('static GMainLoop *gmainloop = NULL;',String.raw`static GMainLoop *gmainloop = NULL;
#include "../VideoCursor.h"
static gint airdesk_video = 0;
static gint airdesk_audio_until = 0;
static const char *airdesk_token = getenv("AIRDESK_TOKEN");
static void airdesk_clear_media() {
    playback_clock.reset();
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
    airdesk_poll_cursor(g_atomic_int_get(&airdesk_video) != 0);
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
        airdesk_poll_cursor(false);
        airdesk_clear_media();
        airdesk_report_media();
    }`)
replace('    reconnect:',String.raw`    if (airdesk_token) {
        fprintf(stderr, "%s READY %u\n", airdesk_token, (unsigned)airplay_port);
        fflush(stderr);
    }
    reconnect:`)
replace('    if (open_connections == 0) {\n        playback_clock.reset();','    if (open_connections == 0) {\n        airdesk_clear_media();')
replace('    if (dump_video) {\n        dump_video_to_file','    if (use_video && data->data_len > 0) g_atomic_int_set(&airdesk_video,1);\n    if (dump_video) {\n        dump_video_to_file')
replace('    if (dump_audio) {\n        dump_audio_to_file','    if (use_audio && data->data_len > 0) g_atomic_int_set(&airdesk_audio_until, (gint)(g_get_monotonic_time() / G_USEC_PER_SEC) + 3);\n    if (dump_audio) {\n        dump_audio_to_file')
replace('void audio_stop_coverart_rendering(void *cls) {','void audio_stop_coverart_rendering(void *cls) {\n    g_atomic_int_set(&airdesk_audio_until, 0);')
replace('        config_file = find_uxplay_config_file();','        if (!airdesk_token) config_file = find_uxplay_config_file();')
fs.writeFileSync(file,s);

// Drop stale decoded pictures first, preserving decoder references. The
// compressed input cap is a last resort if the decoder itself stops draining.
const video='uxplay/renderers/video_renderer.c';
if(!fs.existsSync('video_renderer.c.orig'))fs.copyFileSync(video,'video_renderer.c.orig');
s=fs.readFileSync('video_renderer.c.orig','utf8');
replace('                g_string_append(launch, "queue ! ");',
        '                g_string_append(launch, "queue max-size-buffers=4 max-size-time=150000000 ! ");');
replace('                g_string_append(launch, "videoscale ! ");',
        `                g_string_append(launch, "videoscale ! ");
                if (!jpeg_pipeline && video_sync) {
                    g_string_append(launch, "queue leaky=downstream max-size-buffers=4 max-size-time=120000000 max-size-bytes=0 ! ");
                }`);
replace('            g_string_free(launch, TRUE);\n            gst_caps_unref(caps);',
        `            if (!jpeg_pipeline && video_sync) {
                g_object_set(renderer_type[i]->appsrc, "max-buffers", (guint64) 12,
                             "max-bytes", (guint64) 16777216, "leaky-type", GST_APP_LEAKY_TYPE_DOWNSTREAM, NULL);
            }
            g_string_free(launch, TRUE);
            gst_caps_unref(caps);`);
fs.writeFileSync(video,s);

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

// Listening on all addresses let Windows source our announcements from
// Hyper-V even when IP_MULTICAST_IF selected Wi-Fi. Bind this socket to the
// same address we join, advertise, and use for the firewall rule.
replace('    unsigned char ttl = 255;\n    unsigned char loop = 1;',
        '    DWORD ttl = 255;\n    DWORD loop = 1;');
replace('    addr.sin_addr.s_addr = htonl(INADDR_ANY);',
        '    addr.sin_addr.s_addr = iface_addr ? iface_addr : htonl(INADDR_ANY);');
replace(`        setsockopt(fd, IPPROTO_IP, IP_MULTICAST_IF, (const char *) &iface, sizeof(iface));`,
        `        if (setsockopt(fd, IPPROTO_IP, IP_MULTICAST_IF, (const char *) &iface, sizeof(iface)) == -1) {
            int error = SOCKET_GET_ERROR();
            CLOSESOCKET(fd);
            return -error;
        }`);
// If group membership fails, don't silently join a different interface.
replace(`        if (iface_addr) {
            mreq.imr_interface.s_addr = htonl(INADDR_ANY);
            if (setsockopt(fd, IPPROTO_IP, IP_ADD_MEMBERSHIP,
                           (const char *) &mreq, sizeof(mreq)) == 0) {
                return fd;
            }
        }
`, '');

// RFC 6762 section 8.3: repeat the complete initial announcement at
// increasing intervals. The existing 250 ms select loop owns the timer.
// No periodic advertisements once this short startup burst finishes.
replace('    int running;\n    thread_handle_t thread;',
        '    int running;\n    ULONGLONG announce_at;\n    unsigned int retry_ms;\n    thread_handle_t thread;');
replace('    mdns_announce_locked(mdnsd, ttl);',
        `    mdns_announce_locked(mdnsd, ttl);
    if (ttl && mdnsd->airplay.registered && mdnsd->raop.registered) {
        mdnsd->retry_ms = 1000;
        mdnsd->announce_at = GetTickCount64() + mdnsd->retry_ms;
    }`);
replace('        running = mdnsd->running;',
        `        running = mdnsd->running;
        if (running && mdnsd->announce_at && GetTickCount64() >= mdnsd->announce_at) {
            mdns_announce_locked(mdnsd, MDNSD_TTL_SERVICE);
            mdnsd->retry_ms *= 2;
            mdnsd->announce_at = mdnsd->retry_ms <= 4000 ? GetTickCount64() + mdnsd->retry_ms : 0;
        }`);
replace('    mdns_send_service_locked(mdnsd, service, 0, 0, MDNS_FAMILY_IPV4, NULL);',
        '    mdnsd->announce_at = 0;\n    mdns_send_service_locked(mdnsd, service, 0, 0, MDNS_FAMILY_IPV4, NULL);');
replace('        mdnsd->running = 0;\n        fd4 = mdnsd->sock_fd4;',
        '        mdnsd->running = 0;\n        mdnsd->announce_at = 0;\n        fd4 = mdnsd->sock_fd4;');
fs.writeFileSync(mdns,s);

// AAC arrives ahead of video. Bound its queues separately, keeping
// audio-only ALAC playback unchanged.
const audio='uxplay/renderers/audio_renderer.c';
if(!fs.existsSync('audio_renderer.c.orig'))fs.copyFileSync(audio,'audio_renderer.c.orig');
s=fs.readFileSync('audio_renderer.c.orig','utf8');
replace('        g_string_append(launch, "queue ! ");',
        `        g_string_append(launch, (i == 0 || i == 2) && *video_sync ?
            "queue max-size-time=500000000 max-size-buffers=64 ! " : "queue ! ");`);
replace('        gst_caps_unref(caps);\n    }\n    g_object_unref(clock);',
        `        if ((i == 0 || i == 2) && *video_sync) {
            g_object_set(renderer_type[i]->appsrc, "max-buffers", (guint64) 16,
                         "leaky-type", GST_APP_LEAKY_TYPE_DOWNSTREAM, NULL);
        }
        gst_caps_unref(caps);
    }
    g_object_unref(clock);`);
fs.writeFileSync(audio,s);
