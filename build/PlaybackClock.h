#pragma once
#include <algorithm>
#include <cstdint>
#include <mutex>

// Both GStreamer pipelines use the Windows realtime clock. The receiver
// supplies a continuously updated local estimate for each sender timestamp.
// Keep one mapping for both callbacks, including while NTP is unavailable.
class PlaybackClock {
    using Time = int64_t;
    static constexpr Time ms = 1000000;
    static constexpr unsigned capacity = 64;
    struct Sample { Time at, offset; };
    Sample history[capacity] = {};
    unsigned next = 0;
    Time offset = 0, lastArrival = 0, lastSender = 0, lastVideo = 0, lateSince = 0;
    std::mutex lock;

    static Time clamp(Time x, Time lo, Time hi) {
        return x < lo ? lo : (x > hi ? hi : x);
    }
    void clear() {
        for (auto &sample : history) sample = {};
        next = 0;
        offset = lastArrival = lastSender = lastVideo = lateSince = 0;
    }
public:
    void reset() {
        std::lock_guard<std::mutex> guard(lock);
        clear();
    }

    uint64_t video(uint64_t remote, uint64_t local, uint64_t arrival) {
        std::lock_guard<std::mutex> guard(lock);
        const Time now = Time(arrival);
        // The upstream NTP conversion has already shifted the sender epoch
        // close to our own. Never let an invalid timestamp poison the window.
        const Time observed = Time(arrival - remote);
        if (!now || !remote || observed < -86400000*ms || observed > 86400000*ms)
            return arrival;
        const Time sender = now - observed;
        const Time elapsed = now - lastArrival;
        const Time lead = offset - observed;
        if (lastArrival) {
            // Don't retime a burst of stale frames after a network stall.
            // Re-anchor only if the mismatch persists or the timeline jumps.
            if (lead >= -180*ms) lateSince = 0;
            else if (!lateSince) lateSince = now;
            if (elapsed < 0 || elapsed > 2000*ms || sender < lastSender - 500*ms ||
                lead > 350*ms || (lateSince && now - lateSince >= 300*ms))
                clear();
        }

        // Estimate normal arrival jitter over ~2 seconds. Ignore single
        // outliers, allow 24 ms for decoding and cap video lookahead at 120 ms.
        // One TCP burst is one delay observation. Keep the freshest frame
        // so draining a backlog doesn't inflate the jitter reserve.
        const unsigned recent = (next + capacity - 1) % capacity;
        if (lastArrival && elapsed < 5*ms) history[recent] = {now, observed};
        else {
            history[next] = {now, observed};
            next = (next + 1) % capacity;
        }
        Time ordered[capacity];
        unsigned n = 0;
        for (auto s : history)
            if (s.at && now - s.at <= 2000*ms) ordered[n++] = s.offset;
        std::sort(ordered, ordered + n);
        const Time earliest = ordered[(n-1)/10];
        const Time latest = ordered[(n-1)*95/100];
        const Time ceiling = earliest + 120*ms;
        const Time reserve = clamp(latest + 24*ms, earliest, ceiling);
        const Time ntp = local ? Time(local - remote) : observed;
        const Time target = local ? clamp(ntp, reserve, ceiling) : reserve;
        if (!lastArrival) offset = target;
        else {
            // Follow drift gradually. Grow the jitter reserve faster than
            // releasing it, with a per-update bound even after a long gap.
            const Time step = clamp(elapsed, 0, 100*ms);
            offset += clamp(target - offset, -step/200, step/40);
        }
        if (offset > observed + 120*ms) offset = observed + 120*ms;
        Time pts = sender + offset;
        if (lastVideo && pts <= lastVideo) pts = lastVideo + 1;
        lastVideo = clamp(pts, 0, now + 120*ms);
        lastArrival = now;
        lastSender = sender;
        return uint64_t(lastVideo);
    }

    uint64_t audio(uint64_t remote, uint64_t local, uint64_t arrival) {
        std::lock_guard<std::mutex> guard(lock);
        // AAC is normally sent ~200 ms ahead of video. Do not use that
        // lead to estimate network jitter or feed it back into the video.
        Time delta = local ? Time(local - arrival) : 0;
        if (lastArrival && remote && Time(arrival) >= lastArrival &&
            Time(arrival) - lastArrival < 2000*ms) {
            delta = Time(remote + offset - arrival);
        }
        return arrival + clamp(delta, -200*ms, 500*ms);
    }
};
