// Included by the Windows receiver and the video test.
#pragma once
#include <windows.h>

// SetCursor must run on GStreamer's window thread. Only ask that thread
// to hide the pointer while our own borderless video is under the mouse.
static const UINT cursor_message = RegisterWindowMessageW(L"AirDesk.HideVideoCursor");

static DWORD fullscreen_thread(HWND window, POINT &pt) {
    DWORD pid = 0;
    if (!window || window != GetForegroundWindow()) return 0;
    DWORD thread = GetWindowThreadProcessId(window, &pid);
    if (!thread || pid != GetCurrentProcessId()) return 0;
    WCHAR name[32];
    if (!GetClassNameW(window, name, 32) || lstrcmpW(name, L"GSTD3D11") ||
        (GetWindowLongW(window, GWL_STYLE) & WS_OVERLAPPEDWINDOW) ||
        IsIconic(window) || !GetCursorPos(&pt) || WindowFromPoint(pt) != window) return 0;
    return thread;
}

static LRESULT CALLBACK video_cursor_message(int code, WPARAM action, LPARAM data) {
    if (code == HC_ACTION && action == PM_REMOVE) {
        const MSG *msg = reinterpret_cast<const MSG *>(data);
        LASTINPUTINFO input = {sizeof(input), 0};
        POINT pt;
        if (msg->message == cursor_message && fullscreen_thread(msg->hwnd, pt) &&
            GetLastInputInfo(&input) && input.dwTime == msg->wParam &&
            GetTickCount() - input.dwTime >= 2000) {
            SetCursor(NULL);
        }
    }
    return CallNextHookEx(NULL, code, action, data);
}

// Called from the existing 150 ms receiver timer. The normal window class
// cursor returns on mouse movement. Request it explicitly for keyboard
// exits, focus changes and other activity without pointer movement.
static void airdesk_poll_cursor(bool playing) {
    static HWND video = NULL;
    static HHOOK handler = NULL;
    static DWORD stationary = 0;
    static POINT previous = {};
    POINT pt = {};
    HWND current = playing ? GetForegroundWindow() : NULL;
    DWORD thread = fullscreen_thread(current, pt);
    if (!thread) current = NULL;
    LASTINPUTINFO input = {sizeof(input), 0};
    bool moved = current != video || pt.x != previous.x || pt.y != previous.y;
    if (!current || moved || !GetLastInputInfo(&input) || GetTickCount() - input.dwTime < 2000) {
        if (handler) {
            UnhookWindowsHookEx(handler);
            handler = NULL;
            DWORD pid = 0;
            GetWindowThreadProcessId(video, &pid);
            if (pid == GetCurrentProcessId())
                PostMessageW(video, WM_SETCURSOR, (WPARAM)video, MAKELPARAM(HTCLIENT, WM_MOUSEMOVE));
        }
        if (moved) stationary = GetTickCount();
        previous = pt;
        video = current;
        return;
    }
    if (GetTickCount() - stationary < 2000) return;
    if (!handler && cursor_message)
        handler = SetWindowsHookExW(WH_GETMESSAGE, video_cursor_message, NULL, thread);
    CURSORINFO cursor = {sizeof(cursor)};
    if (handler && GetCursorInfo(&cursor) && cursor.hCursor)
        PostMessageW(video, cursor_message, input.dwTime, 0);
}
