#include "PlaybackClock.h"
#include <cassert>
#include <cstdio>
#include <cstdlib>

using Time = int64_t;
constexpr Time ms = 1000000;
constexpr Time start = 1800000000000000000LL;
constexpr Time frame = 1000000000 / 30;

static void session(int ppm, bool haveNtp) {
    PlaybackClock clock;
    Time previous = 0, minLead = 999*ms, maxLead = -999*ms;
    Time measured = 0;
    for (int i=0; i<2*3600*30; ++i) {
        const Time t = i*frame;
        const Time sender = start + t + t*ppm/1000000;
        const Time now = start + t + ((i*7)%13)*ms;
        // Renew the NTP estimate every three seconds, as the receiver does.
        if (i%90==0) measured = -t*ppm/1000000;
        const Time local = haveNtp ? sender + measured + 45*ms : 0;
        const Time pts = clock.video(sender, local, now);
        const Time lead = pts - now;
        minLead = std::min(lead, minLead);
        maxLead = std::max(lead, maxLead);
        assert(lead >= 0 && lead <= 120*ms);
        if (previous) assert(std::abs(pts-previous-frame)<2*ms);
        previous = pts;
        const Time audio = clock.audio(sender+200*ms, local ? local+200*ms : 0, now);
        assert(audio-pts == 200*ms);
    }
    std::printf("2h, %+d ppm, NTP %s: video lead %.2f to %.2f ms\n",ppm,
                haveNtp ? "on" : "off", minLead/1e6, maxLead/1e6);
}

int main() {
    session(100,true);
    session(-100,true);
    session(80,false);
    session(-80,false);
    PlaybackClock clock;
    Time t=start;
    auto push=[&](Time jitter) {
        t+=frame;
        return Time(clock.video(t,t,t+jitter))-t;
    };
    for (int i=0;i<100;++i) push(0);
    const Time steady=push(0);
    for (int i=0;i<120;++i) push(i%4==0 ? 28*ms : 0);
    const Time busy=push(0);
    assert(busy>=steady+20*ms && busy<=120*ms);
    for (int i=0;i<300;++i) push(0);
    assert(std::abs(push(0)-steady)<ms);
    // A half-second stall followed by a burst should not permanently move
    // the clock or turn stale frames into newly scheduled video.
    const Time resume=t+15*frame;
    for (int i=0;i<15;++i) {
        t+=frame;
        Time pts=clock.video(t,t,resume);
        if (i==0) assert(pts < resume-180*ms);
        assert(pts<=resume+120*ms);
    }
    for(int i=0;i<150;++i) push(0);
    assert(std::abs(push(0)-steady)<ms);
    // Persistent timestamp changes must recover instead of dropping forever.
    for(int i=0;i<15;++i) push(500*ms);
    assert(push(500*ms)>=500*ms);
    t+=5*1000*ms;
    assert(push(0)==steady);
    Time pts=clock.video(t+2000*ms,t+2000*ms,t+frame);
    assert(pts<=t+frame+120*ms);
    assert(clock.audio(t+5000*ms,t+5000*ms,t)<=uint64_t(t+500*ms));
    clock.reset();
    assert(clock.audio(t,t+200*ms,t)==uint64_t(t+200*ms));
    assert(push(0)==steady);
    std::printf("Jitter reserve %.1f -> %.1f -> %.1f ms. Stall, jumps and reset passed.\n",
                steady/1e6,busy/1e6,push(0)/1e6);
}
