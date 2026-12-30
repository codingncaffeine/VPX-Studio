// Stands in for Visual Pinball in the test of the Windows recorder. It shows a gray picture with a green edge, a white bar
// that wanders across it, and a flash with a beep once a second, and it presses F9 by itself after 3, 8 and 10 seconds. A
// larger red window beside it is one that must not be recorded. After 13 seconds it is gone, in the middle of a recording.
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <math.h>
#include <mmsystem.h>

enum { WIDTH = 640, HEIGHT = 360, RATE = 48000 };
static short sound[RATE];
static ULONGLONG start;

static LRESULT CALLBACK on_message(HWND window, UINT message, WPARAM a, LPARAM b)
{
    return DefWindowProcW(window, message, a, b);
}

static void fill(HDC to, int x, int y, int width, int height, COLORREF color)
{
    RECT area = {x, y, x + width, y + height};
    HBRUSH brush = CreateSolidBrush(color);
    FillRect(to, &area, brush);
    DeleteObject(brush);
}

static void press(void)
{
    INPUT key[2] = {{.type = INPUT_KEYBOARD}, {.type = INPUT_KEYBOARD}};
    key[0].ki.wScan = key[1].ki.wScan = 0x43;
    key[0].ki.dwFlags = KEYEVENTF_SCANCODE;
    key[1].ki.dwFlags = KEYEVENTF_SCANCODE | KEYEVENTF_KEYUP;
    SendInput(2, key, sizeof *key);
}

int main(void)
{
    SetProcessDPIAware();
    WNDCLASSW kind = {.lpfnWndProc = on_message, .hInstance = GetModuleHandleW(NULL), .lpszClassName = L"SDL_app"};
    RegisterClassW(&kind);
    HWND other = CreateWindowExW(0, L"SDL_app", L"Visual Pinball Backglass", WS_POPUP | WS_VISIBLE, 0, 0, 900, 600, NULL, NULL, kind.hInstance, NULL);
    RECT size = {0, 0, WIDTH, HEIGHT};
    AdjustWindowRect(&size, WS_OVERLAPPEDWINDOW, FALSE);
    HWND window = CreateWindowExW(WS_EX_TOPMOST, L"SDL_app", L"Visual Pinball Player", WS_OVERLAPPEDWINDOW | WS_VISIBLE, 60, 60, size.right - size.left, size.bottom - size.top, NULL, NULL, kind.hInstance, NULL);

    // A tenth of a second of 1000 Hz at the start of every second.
    for (int i = 0; i < RATE / 10; i++) sound[i] = (short)(8000 * sin(i * 2 * 3.14159265358979 * 1000 / RATE));
    WAVEFORMATEX format = {WAVE_FORMAT_PCM, 1, RATE, RATE * 2, 2, 16, 0};
    HWAVEOUT out = NULL;
    WAVEHDR header = {.lpData = (LPSTR)sound, .dwBufferLength = sizeof sound, .dwFlags = WHDR_BEGINLOOP | WHDR_ENDLOOP, .dwLoops = 1000};
    if (waveOutOpen(&out, WAVE_MAPPER, &format, 0, 0, CALLBACK_NULL) == MMSYSERR_NOERROR) waveOutPrepareHeader(out, &header, sizeof header);

    HDC dc = GetDC(window), memory = CreateCompatibleDC(dc), side = GetDC(other);
    SelectObject(memory, CreateCompatibleBitmap(dc, WIDTH, HEIGHT));
    if (out) waveOutWrite(out, &header, sizeof header);
    start = GetTickCount64();
    static const ULONGLONG presses[] = {3000, 8000, 10000};
    unsigned pressed = 0;
    for (ULONGLONG now; (now = GetTickCount64() - start) < 13000; Sleep(5))
    {
        MSG message;
        while (PeekMessageW(&message, NULL, 0, 0, PM_REMOVE)) DispatchMessageW(&message);
        if (GetForegroundWindow() != window) SetForegroundWindow(window);
        fill(side, 0, 0, 900, 600, RGB(255, 0, 0));
        fill(memory, 0, 0, WIDTH, HEIGHT, RGB(0, 255, 0));
        fill(memory, 8, 8, WIDTH - 16, HEIGHT - 16, RGB(51, 51, 51));
        fill(memory, 20 + (int)(now / 10 % 560), 200, 40, 80, RGB(255, 255, 255));
        if (now % 1000 < 100) fill(memory, 40, 40, 120, 80, RGB(0, 0, 255));
        BitBlt(dc, 0, 0, WIDTH, HEIGHT, memory, 0, 0, SRCCOPY);
        if (pressed < 3 && now >= presses[pressed]) { press(); pressed++; }
    }

    return 0;
}
