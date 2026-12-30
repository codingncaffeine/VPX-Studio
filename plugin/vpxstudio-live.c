// license:GPLv3+

// Tells VPX Studio what is in a machine's memory while its table is being played. It only reads the machine, and it does
// nothing at all unless VPX Studio started the table: only then is there a file that says what to read and where to write it.
//
// It can also hide the score display that a table draws, for a player who has Visual Pinball's own score panel: see OnFrame.
//
// The first line of that file is the path of the file to write, and the second the ROM it asks about. Each line after
// them is an address and a length, in hex. When another ROM runs, only the names are written, and the file is read again
// now and then: a table can choose its ROM itself, and VPX Studio asks about the right one once it knows the name.
// Whenever a byte changes, the output is written over with one line: the machine's name, its ROM's, then all the bytes
// in hex, with -- for one that can't be read. A full stop ends the line.
//
// A second line says how often each switch on the table has closed since the machine was switched on, such as 41:3, for
// those that have. A ball is over a switch for a few milliseconds only, so they are watched all the time.
//
// A request can also have lines such as "picture 1f27...", each with the FNV-1a sum of a picture on the machine's display:
// its dots from the top left, one byte for each. On a display made of letters it is the sum of one line of them, two bytes
// for each letter with a bit for every segment that is lit, the low byte first. A third line of the output says how often each of them has come up.
//
// A request can have the lines "record NAME" and "library PATH" as well. The emulator then keeps every switch of the game with
// its time, in files of that name in its own "inp" folder. PATH is the emulator's library, which is only used when Visual
// Pinball has it loaded already. One that can't record is left alone.
//
// Some machines run their game as an ordinary program, and the emulator doesn't give out its memory. A request for one has lines
// such as "program 108000 6f3a...", each with an address and 64 bytes that are there. The plugin then looks for the program in the
// memory of this process, which it shares with the emulator, and reads from there. A line that starts with "file" has bytes that
// are there in a copy of the program's file, but not in the running program.
//
// A last line says how loud the machine's own sound has been since it was switched on, such as "sound 05714 013613 001130":
// the highest level in ten-thousandths of full scale, the loudness of the parts with sound in hundred-thousandths of full
// scale, and how long those parts were, in tenths of a second. The samples are the emulator's, before Visual Pinball
// makes them louder or softer, and they are only measured.
//
// It is plain C, so that the built file runs on systems older than the one it was built on.

#ifndef _WIN32
#define _POSIX_C_SOURCE 200809L
#define _FILE_OFFSET_BITS 64
#endif

#include "plugins/MsgPlugin.h"
#include "plugins/ControllerPlugin.h"
#include "PinMAMEPlugin.h"

#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#ifdef _WIN32
#include <windows.h>
#else
#include <dlfcn.h>
#include <fcntl.h>
#include <pthread.h>
#include <time.h>
#include <unistd.h>
#endif

// The one in the header is for C++ only.
#ifdef _WIN32
#define EXPORT __declspec(dllexport)
#else
#define EXPORT __attribute__((visibility("default")))
#endif

#define INTERVAL 0.1 // seconds
#define MAX_RANGES 256
#define MAX_BYTES 4096
#define MAX_NAME 64
#define LOOKS_BETWEEN_READS 5
#define MAX_SOURCES 64
#define MAX_SWITCHES 512
#define PICTURE_INTERVAL 0.03 // seconds
#define MAX_PICTURES 256
#define MAX_DISPLAYS 16
#define MAX_LETTER_LINES 32
#define MAX_SCRIPT 262144
#define LIT 0.25f
#define SOUND_PIECE 0.1 // seconds
#define SOUND_STEPS 200 // half a decibel each, from 80 below full scale to 20 above
#define SOUND_LOWEST -80.0
#define SOUND_SILENCE 1e-6 // 60 below full scale
#define SOUND_FAR_BELOW 0.1
#define MAX_MARKS 4
#define MARK_LENGTH 64
#define SEARCH_PIECE 0x100000
#define SEARCH_STEP 16
#define SEARCH_PAUSE 1000 // milliseconds
#define FIRST_SUM 0xcbf29ce484222325u

static const MsgPluginAPI* api;
static uint32_t endpoint;
static unsigned int machineStateId, readMemoryId;
static struct { uint32_t address, length; } ranges[MAX_RANGES];
static unsigned int rangeCount;
static FILE* output;
static char line[(2 * MAX_BYTES) + (2 * MAX_NAME) + 8], last[sizeof(line)];
static char wanted[MAX_NAME + 1];
static int stopping, looks;
static char recording[MAX_NAME + 1], library[2048];
static unsigned int machineIsMadeId;

// The switches belong to the emulator, which says when they are about to change. The watcher looks at them only while it
// has the lock, and so does whoever changes what is written here.
static unsigned int stateSourcesId, sourcesChangedId;
static const StateDef* switches;
static unsigned int switchCount;
static unsigned char wasClosed[MAX_SWITCHES];
static unsigned int closings[MAX_SWITCHES];
static short numbers[MAX_SWITCHES];
static int watching, watcherStops;
static char switchLine[(MAX_SWITCHES * 18) + 8], lastSwitchLine[sizeof(switchLine)];

static unsigned int displaySourcesId, letterSourcesId, lastFrame;
static uint64_t pictures[MAX_PICTURES], lastPicture, lastLetters[MAX_LETTER_LINES];
static unsigned int pictureCount, shown[MAX_PICTURES];
static char pictureLine[(MAX_PICTURES * 28) + 8], lastPictureLine[sizeof(pictureLine)];

// The sound is measured in short pieces. How many pieces were how loud is all that is kept, so that a long game takes
// no more room than a short one.
static unsigned int audioUpdateId, audioSourcesId;
static uint64_t machineSound;
static int machineSoundKnown;
static double pieceSum, piecesPower[SOUND_STEPS], soundPeak;
static unsigned int pieceCount, piecesAt[SOUND_STEPS], soundLooks;
static char soundLine[40], lastSoundLine[sizeof(soundLine)];

#ifdef _WIN32
static CRITICAL_SECTION lock;
static HANDLE watcher;
static void Lock(void) { EnterCriticalSection(&lock); }
static void Unlock(void) { LeaveCriticalSection(&lock); }
static void Rest(void) { Sleep(1); }
#else
static pthread_mutex_t lock = PTHREAD_MUTEX_INITIALIZER;
static pthread_t watcher;
static void Lock(void) { pthread_mutex_lock(&lock); }
static void Unlock(void) { pthread_mutex_unlock(&lock); }
static void Rest(void)
{
   const struct timespec millisecond = { .tv_sec = 0, .tv_nsec = 1000000 };
   nanosleep(&millisecond, NULL);
}
#endif

// The running program, found by its marks. Its memory can go away at any time, so it is only read in ways that fail
// instead of stopping the game.
typedef struct { uint32_t address; int isLoaded; uint8_t bytes[MARK_LENGTH]; } Mark;
static Mark marks[MAX_MARKS];
static unsigned int markCount;
static uint64_t program;
static int finding, finderStops;
static uint8_t piece[SEARCH_PIECE + MARK_LENGTH];

#ifdef _WIN32
static HANDLE finder;
static size_t ReadOwn(uint64_t address, uint8_t* bytes, size_t length)
{
   SIZE_T read = 0;
   return ReadProcessMemory(GetCurrentProcess(), (const void*)(uintptr_t)address, bytes, length, &read) ? read : 0;
}
#else
static pthread_t finder;
static size_t ReadOwn(uint64_t address, uint8_t* bytes, size_t length)
{
   const int memory = open("/proc/self/mem", O_RDONLY | O_CLOEXEC);
   const ssize_t read = memory >= 0 ? pread(memory, bytes, length, (off_t)address) : -1;
   if (memory >= 0)
      close(memory);
   return read > 0 ? (size_t)read : 0;
}
#endif

static int IsProgramAt(uint64_t start, const Mark* known, unsigned int count)
{
   uint8_t bytes[MARK_LENGTH];
   for (unsigned int index = 0; index < count; index++)
   {
      const int isThere = ReadOwn(start + known[index].address, bytes, MARK_LENGTH) == MARK_LENGTH && memcmp(bytes, known[index].bytes, MARK_LENGTH) == 0;
      if (isThere != known[index].isLoaded)
         return 0;
   }
   return count > 0;
}

static int MayFind(void)
{
   Lock();
   const int may = !finderStops;
   Unlock();
   return may;
}

static uint64_t SearchBlock(uint64_t start, uint64_t end, const Mark* known, unsigned int count)
{
   if (end - start < (uint64_t)known[0].address + MARK_LENGTH)
      return 0;

   for (uint64_t at = start + known[0].address; at < end && MayFind(); at += SEARCH_PIECE)
   {
      const size_t length = ReadOwn(at, piece, end - at < sizeof(piece) ? (size_t)(end - at) : sizeof(piece));
      for (size_t offset = 0; offset + MARK_LENGTH <= length; offset += SEARCH_STEP)
      {
         if (memcmp(piece + offset, known[0].bytes, MARK_LENGTH) == 0 && IsProgramAt(at + offset - known[0].address, known, count))
            return at + offset - known[0].address;
      }
   }
   return 0;
}

static uint64_t Search(const Mark* known, unsigned int count)
{
   uint64_t found = 0;
#ifdef _WIN32
   MEMORY_BASIC_INFORMATION block;
   for (const uint8_t* at = NULL; found == 0 && MayFind() && VirtualQuery(at, &block, sizeof(block)) != 0; at = (const uint8_t*)block.BaseAddress + block.RegionSize)
   {
      if (block.State == MEM_COMMIT && block.Type == MEM_PRIVATE && block.Protect == PAGE_READWRITE)
         found = SearchBlock((uint64_t)(uintptr_t)block.BaseAddress, (uint64_t)(uintptr_t)block.BaseAddress + block.RegionSize, known, count);
   }
#else
   FILE* const blocks = fopen("/proc/self/maps", "r");
   char text[512];
   while (blocks != NULL && found == 0 && MayFind() && fgets(text, sizeof(text), blocks) != NULL)
   {
      unsigned long long start, end;
      char access[8];
      if (sscanf(text, "%llx-%llx %7s", &start, &end, access) == 3 && access[0] == 'r' && access[1] == 'w' && access[3] == 'p')
         found = SearchBlock(start, end, known, count);
   }
   if (blocks != NULL)
      fclose(blocks);
#endif
   return found;
}

static void FindProgram(void)
{
   while (MayFind())
   {
      Mark known[MAX_MARKS];
      Lock();
      const unsigned int count = program == 0 ? markCount : 0;
      memcpy(known, marks, sizeof(known));
      Unlock();
      const uint64_t found = count > 0 ? Search(known, count) : 0;
      Lock();
      if (found != 0 && memcmp(known, marks, sizeof(known)) == 0)
         program = found;
      Unlock();
      for (int pause = 0; pause < SEARCH_PAUSE && MayFind(); pause++)
         Rest();
   }
}

#ifdef _WIN32
static DWORD WINAPI Find(LPVOID unused)
{
   (void)unused;
   FindProgram();
   return 0;
}
#else
static void* Find(void* unused)
{
   (void)unused;
   FindProgram();
   return NULL;
}
#endif

// Where the program is, or 0 while it isn't known.
static uint64_t ProgramNow(void)
{
   if (!finding)
   {
#ifdef _WIN32
      finder = CreateThread(NULL, 0, Find, NULL, 0, NULL);
      finding = finder != NULL;
#else
      finding = pthread_create(&finder, NULL, Find, NULL) == 0;
#endif
   }

   Lock();
   if (program != 0 && !IsProgramAt(program, marks, markCount))
      program = 0;
   const uint64_t now = program;
   Unlock();
   return now;
}

static unsigned char IsClosed(unsigned int index)
{
   uint8_t state = 0;
   switches[index].GetState(switches[index].callContext, &state);
   return state != 0;
}

static void WatchSwitches(void)
{
   for (;;)
   {
      Lock();
      if (watcherStops)
      {
         Unlock();
         return;
      }

      for (unsigned int index = 0; index < switchCount; index++)
      {
         const unsigned char closed = IsClosed(index);
         if (closed && !wasClosed[index])
            closings[index]++;
         wasClosed[index] = closed;
      }

      Unlock();
      Rest();
   }
}

#ifdef _WIN32
static DWORD WINAPI Watch(LPVOID unused)
{
   (void)unused;
   WatchSwitches();
   return 0;
}
#else
static void* Watch(void* unused)
{
   (void)unused;
   WatchSwitches();
   return NULL;
}
#endif

// The emulator's list of switches is no longer good. The next look asks for the new one.
static void MSGPIAPI OnSourcesChanged(const unsigned int id, void* context, void* data)
{
   (void)id;
   (void)context;
   (void)data;
   Lock();
   switches = NULL;
   switchCount = 0;
   Unlock();
}

static void FindSwitches(const char* rom)
{
   static StateSrcId sources[MAX_SOURCES];
   GetStateSrcMsg message = { .maxEntryCount = MAX_SOURCES, .count = 0, .entries = sources };
   if (switches != NULL || rom == NULL)
      return;

   api->BroadcastMsg(endpoint, stateSourcesId, &message);
   for (unsigned int source = 0; source < message.count && source < MAX_SOURCES; source++)
   {
      const StateSrcId* const found = &sources[source];
      int isGood = found->id.resId == PMPI_GROUP_SWITCH && found->name != NULL && strcmp(found->name, "Switches") == 0 && found->nStates > 0 && found->nStates <= MAX_SWITCHES;
      for (unsigned int index = 0; isGood && index < found->nStates; index++)
         isGood = found->stateDefs[index].GetState != NULL && found->stateDefs[index].dataFormat == CTLPI_STATE_FORMAT_UINT8;
      if (!isGood)
         continue;

      Lock();
      switches = found->stateDefs;
      switchCount = found->nStates;
      for (unsigned int index = 0; index < switchCount; index++)
      {
         closings[index] = 0;
         wasClosed[index] = IsClosed(index);
         numbers[index] = (short)switches[index].mappingId;
      }
      Unlock();
      break;
   }

   if (switches != NULL && !watching)
   {
#ifdef _WIN32
      watcher = CreateThread(NULL, 0, Watch, NULL, 0, NULL);
      watching = watcher != NULL;
#else
      watching = pthread_create(&watcher, NULL, Watch, NULL) == 0;
#endif
   }
}

static void WriteSwitches(void)
{
   char* at = switchLine;
   Lock();
   for (unsigned int index = 0; index < switchCount; index++)
   {
      if (closings[index] > 0)
         at += snprintf(at, 19, "%d:%u ", numbers[index], closings[index]);
   }
   Unlock();
   strcpy(at, ".\n");
}

// The machine's own sound is the one the emulator calls its own. Other plugins play sounds too, which are not measured.
static int IsMachineSound(const CtlResId source)
{
   static AudioSrcId sources[MAX_SOURCES];
   GetAudioSrcMsg message = { .maxEntryCount = MAX_SOURCES, .count = 0, .entries = sources };
   if (machineSoundKnown)
      return source.id == machineSound;

   api->BroadcastMsg(endpoint, audioSourcesId, &message);
   for (unsigned int index = 0; index < message.count && index < MAX_SOURCES; index++)
   {
      const char* const name = sources[index].name;
      if (name != NULL && (strcmp(name, "PinMAME") == 0 || strcmp(name, "VPMU") == 0))
      {
         machineSound = sources[index].id.id;
         machineSoundKnown = 1;
         return source.id == machineSound;
      }
   }

   return 0;
}

static void MSGPIAPI OnSound(const unsigned int id, void* context, void* data)
{
   const AudioUpdateMsg* const sound = (const AudioUpdateMsg*)data;
   (void)id;
   (void)context;
   if (sound == NULL || sound->buffer == NULL || sound->sampleRate < 8000 || !IsMachineSound(sound->sourceId))
      return;

   const unsigned int channels = sound->channelFormat == CTLPI_AUDIO_FORMAT_CHANNEL_STEREO ? 2 : 1;
   const int isFloat = sound->sampleFormat == CTLPI_AUDIO_FORMAT_SAMPLE_FLOAT;
   const unsigned int frames = sound->bufferSize / (channels * (isFloat ? (unsigned int)sizeof(float) : (unsigned int)sizeof(int16_t)));
   const unsigned int piece = (unsigned int)(sound->sampleRate * SOUND_PIECE);
   const double volume = sound->volume;
   for (unsigned int frame = 0; frame < frames; frame++)
   {
      double power = 0;
      for (unsigned int channel = 0; channel < channels; channel++)
      {
         double sample;
         if (isFloat)
         {
            float value;
            memcpy(&value, sound->buffer + (((frame * channels) + channel) * sizeof(float)), sizeof(float));
            sample = value;
         }
         else
         {
            int16_t value;
            memcpy(&value, sound->buffer + (((frame * channels) + channel) * sizeof(int16_t)), sizeof(int16_t));
            sample = value / 32768.0;
         }

         sample *= volume;
         if (!(fabs(sample) < 100.0)) // also leaves out what is not a number
            continue;
         if (fabs(sample) > soundPeak)
            soundPeak = fabs(sample);
         power += sample * sample;
      }

      pieceSum += power / channels;
      if (++pieceCount >= piece)
      {
         const double mean = pieceSum / pieceCount;
         if (mean > SOUND_SILENCE)
         {
            int step = (int)((10.0 * log10(mean) - SOUND_LOWEST) * 2.0);
            step = step < 0 ? 0 : step >= SOUND_STEPS ? SOUND_STEPS - 1 : step;
            piecesAt[step]++;
            piecesPower[step] += mean;
         }

         pieceSum = 0;
         pieceCount = 0;
      }
   }
}

// The pieces far below the rest are left out, so that a machine is not taken for soft because it is nearly silent
// between its sounds.
static void WriteSound(void)
{
   double all = 0, kept = 0;
   unsigned int count = 0, keptCount = 0;
   for (int step = 0; step < SOUND_STEPS; step++)
   {
      all += piecesPower[step];
      count += piecesAt[step];
   }

   for (int step = 0; count > 0 && step < SOUND_STEPS; step++)
   {
      if (piecesAt[step] > 0 && piecesPower[step] / piecesAt[step] >= (all / count) * SOUND_FAR_BELOW)
      {
         kept += piecesPower[step];
         keptCount += piecesAt[step];
      }
   }

   const double level = keptCount > 0 ? sqrt(kept / keptCount) : 0;
   const double peak = soundPeak > 9.9999 ? 9.9999 : soundPeak;
   const unsigned int tenths = keptCount > 999999 ? 999999 : keptCount;
   snprintf(soundLine, sizeof(soundLine), "sound %05u %06u %06u.\n", (unsigned int)((peak * 10000.0) + 0.5), (unsigned int)(((level > 9.99999 ? 9.99999 : level) * 100000.0) + 0.5), tenths);
}

static void WritePictures(void)
{
   char* at = pictureLine;
   for (unsigned int index = 0; index < pictureCount; index++)
   {
      if (shown[index] > 0)
         at += snprintf(at, 29, "%08x%08x:%u ", (unsigned int)(pictures[index] >> 32), (unsigned int)pictures[index], shown[index]);
   }
   strcpy(at, ".\n");
}

// One that stays up is counted once.
static void Count(uint64_t sum, uint64_t* before)
{
   for (unsigned int picture = 0; sum != *before && picture < pictureCount; picture++)
      shown[picture] += pictures[picture] == sum;
   *before = sum;
}

static uint64_t Add(uint64_t sum, uint8_t byte)
{
   return (sum ^ byte) * 0x100000001b3u;
}

static void LookAtLetters(void)
{
   static SegSrcId lines[MAX_LETTER_LINES];
   GetSegSrcMsg message = { .maxEntryCount = MAX_LETTER_LINES, .count = 0, .entries = lines };
   api->BroadcastMsg(endpoint, letterSourcesId, &message);
   for (unsigned int index = 0; index < message.count && index < MAX_LETTER_LINES; index++)
   {
      if (lines[index].GetState == NULL)
         continue;

      const SegDisplayFrame frame = lines[index].GetState(lines[index].callContext);
      uint64_t sum = FIRST_SUM;
      for (unsigned int letter = 0; frame.frame != NULL && letter < lines[index].nElements; letter++)
      {
         unsigned int segments = 0;
         for (unsigned int segment = 0; segment < 16; segment++)
            segments |= (unsigned int)(frame.frame[(letter * 16) + segment] > LIT) << segment;
         sum = Add(Add(sum, (uint8_t)segments), (uint8_t)(segments >> 8));
      }
      Count(sum, &lastLetters[index]);
   }
}

static void MSGPIAPI LookAtDisplay(void* unused)
{
   static DisplaySrcId displays[MAX_DISPLAYS];
   GetDisplaySrcMsg message = { .maxEntryCount = MAX_DISPLAYS, .count = 0, .entries = displays };
   (void)unused;
   if (stopping)
      return;

   if (pictureCount > 0)
   {
      api->BroadcastMsg(endpoint, displaySourcesId, &message);
      LookAtLetters();
   }

   for (unsigned int index = 0; index < message.count && index < MAX_DISPLAYS; index++)
   {
      const DisplaySrcId* const display = &displays[index];
      if (display->GetIdentifyFrame == NULL)
         continue;

      const DisplayFrame frame = display->GetIdentifyFrame(display->callContext);
      if (frame.frame != NULL && frame.frameId != lastFrame)
      {
         const uint8_t* const dots = (const uint8_t*)frame.frame;
         uint64_t sum = FIRST_SUM;
         for (unsigned int dot = 0; dot < display->width * display->height; dot++)
            sum = Add(sum, dots[dot]);
         Count(sum, &lastPicture);
         lastFrame = frame.frameId;
      }
      break;
   }

   api->RunOnMainThread(endpoint, PICTURE_INTERVAL, LookAtDisplay, NULL);
}

static int IsWanted(const char* name)
{
   int index = 0;
   if (name == NULL || wanted[0] == 0)
      return 0;
   for (; name[index] != 0 && wanted[index] != 0; index++)
   {
      const char one = name[index] >= 'A' && name[index] <= 'Z' ? (char)(name[index] + 32) : name[index];
      const char other = wanted[index] >= 'A' && wanted[index] <= 'Z' ? (char)(wanted[index] + 32) : wanted[index];
      if (one != other)
         return 0;
   }
   return name[index] == wanted[index];
}

static FILE* OpenPath(const char* utf8, int write)
{
#ifdef _WIN32
   wchar_t wide[1024];
   if (MultiByteToWideChar(CP_UTF8, 0, utf8, -1, wide, 1024) == 0)
      return NULL;
   return _wfopen(wide, write ? L"wb" : L"rb");
#else
   return fopen(utf8, write ? "wb" : "rb");
#endif
}

static FILE* OpenRequest(void)
{
#ifdef _WIN32
   const wchar_t* const name = _wgetenv(L"VPXSTUDIO_LIVE");
   return name != NULL && *name != 0 ? _wfopen(name, L"rb") : NULL;
#else
   const char* const name = getenv("VPXSTUDIO_LIVE");
   return name != NULL && *name != 0 ? OpenPath(name, 0) : NULL;
#endif
}

// The emulator's own function, or NULL when it is not there.
static void* FindInEmulator(const char* name)
{
#ifdef _WIN32
   wchar_t wide[2048];
   if (library[0] == 0 || MultiByteToWideChar(CP_UTF8, 0, library, -1, wide, 2048) == 0)
      return NULL;
   const HMODULE emulator = GetModuleHandleW(wide);
   return emulator != NULL ? (void*)(uintptr_t)GetProcAddress(emulator, name) : NULL;
#else
   void* const emulator = library[0] != 0 ? dlopen(library, RTLD_NOW | RTLD_NOLOAD) : NULL;
   void* const found = emulator != NULL ? dlsym(emulator, name) : NULL;
   if (emulator != NULL)
      dlclose(emulator);
   return found;
#endif
}

static void Record(const char* name)
{
   // It goes by a machine that is not running yet, and says so when one is. There is nothing to do about that here.
   int (*setRecord)(const char*) = NULL;
   void* const found = recording[0] != 0 ? FindInEmulator("PinmameSetRecord") : NULL;
   memcpy(&setRecord, &found, sizeof(setRecord));
   if (setRecord != NULL)
      setRecord(name);
}

// True while this plugin asks for Visual Pinball's interface itself.
static int isAskingForGame;

// The emulator's plugin asks for this interface while it makes a machine for the table's script, just before the machine
// starts. By the time Visual Pinball says that a game starts, the machine has been running for a while.
static void MSGPIAPI OnMachineIsMade(const unsigned int id, void* context, void* data)
{
   (void)id;
   (void)context;
   (void)data;
   if (!isAskingForGame)
      Record(recording);
}

// Runs a script in the table, once a game is on: the file that VPXSTUDIO_SCRIPT names has a routine called VpxStudioHide.
// The table's own script can undo what it does, so it runs often while a game begins and now and then later.
//
// The interface is the one in Visual Pinball's VPXPlugin.h, of which only one function is used here.
typedef struct { int version; void (MSGPIAPI *others[14])(void); void (MSGPIAPI *RunScript)(const char* script); } VisualPinball;

static const MsgPluginAPI* scriptApi;
static uint32_t scriptEndpoint;
static unsigned int frameId, visualPinballId;
static VisualPinball* game;
static char* script;
static uint64_t scriptFrames;
static double scriptNext;

static double Seconds(void)
{
#ifdef _WIN32
   return (double)GetTickCount64() / 1000.0;
#else
   struct timespec now;
   clock_gettime(CLOCK_MONOTONIC, &now);
   return (double)now.tv_sec + (double)now.tv_nsec / 1e9;
#endif
}

static void MSGPIAPI OnFrame(const unsigned int id, void* context, void* data)
{
   static double begun;
   (void)id;
   (void)context;
   (void)data;
   const double now = Seconds();
   if (scriptFrames != 0 && now < scriptNext)
      return;

   if (scriptFrames == 0)
   {
      game = NULL;
      isAskingForGame = 1;
      scriptApi->BroadcastMsg(scriptEndpoint, visualPinballId, &game);
      isAskingForGame = 0;
   }
   if (game == NULL || game->version != 1)
      return;

   if (scriptFrames++ == 0)
   {
      begun = now;
      game->RunScript(script);
   }
   game->RunScript("VpxStudioHide\n");
   scriptNext = now + (now - begun < 15 ? 0.25 : 2);
}

static void LoadScript(const uint32_t sessionId, const MsgPluginAPI* msgApi)
{
#ifdef _WIN32
   const wchar_t* const name = _wgetenv(L"VPXSTUDIO_SCRIPT");
   FILE* const file = name != NULL && *name != 0 ? _wfopen(name, L"rb") : NULL;
#else
   const char* const name = getenv("VPXSTUDIO_SCRIPT");
   FILE* const file = name != NULL && *name != 0 ? fopen(name, "rb") : NULL;
#endif
   if (file == NULL)
      return;

   script = malloc(MAX_SCRIPT + 1);
   const size_t length = script != NULL ? fread(script, 1, MAX_SCRIPT + 1, file) : 0;
   fclose(file);
   if (length == 0 || length > MAX_SCRIPT)
   {
      free(script);
      script = NULL;
      return;
   }

   script[length] = 0;
   scriptApi = msgApi;
   scriptEndpoint = sessionId;
   scriptFrames = 0;
   frameId = msgApi->GetMsgID("VPX", "OnPrepareFrame:1");
   visualPinballId = msgApi->GetMsgID("VPX", "GetAPI:1");
   msgApi->SubscribeMsg(sessionId, frameId, OnFrame, NULL);
}

static void UnloadScript(void)
{
   if (script == NULL)
      return;

   scriptApi->UnsubscribeMsg(frameId, OnFrame, NULL);
   scriptApi->ReleaseMsgID(frameId);
   scriptApi->ReleaseMsgID(visualPinballId);
   free(script);
   script = NULL;
}

static const char* ReadHex(const char* text, uint32_t* value)
{
   *value = 0;
   while (*text == ' ')
      text++;
   for (;; text++)
   {
      if (*text >= '0' && *text <= '9')
         *value = (*value << 4) | (uint32_t)(*text - '0');
      else if (*text >= 'a' && *text <= 'f')
         *value = (*value << 4) | (uint32_t)(*text - 'a' + 10);
      else
         return text;
   }
}

static uint64_t ReadSum(const char* text)
{
   uint32_t high, low;
   char half[9] = { 0 };
   memcpy(half, text, 8);
   ReadHex(half, &high);
   ReadHex(text + 8, &low);
   return ((uint64_t)high << 32) | low;
}

static int ReadRequest(void)
{
   FILE* const request = OpenRequest();
   char text[2048];
   uint32_t total = 0;
   if (request == NULL)
      return 0;

   Lock();
   markCount = 0;
   program = 0;
   memset(marks, 0, sizeof(marks));
   Unlock();
   rangeCount = 0;
   pictureCount = 0;
   wanted[0] = 0;
   if (fgets(text, sizeof(text), request) != NULL && output == NULL)
   {
      text[strcspn(text, "\r\n")] = 0;
      output = OpenPath(text, 1);
   }

   if (fgets(text, sizeof(text), request) != NULL)
   {
      text[strcspn(text, "\r\n")] = 0;
      strncpy(wanted, text, MAX_NAME);
      wanted[MAX_NAME] = 0;
   }

   while (output != NULL && fgets(text, sizeof(text), request) != NULL)
   {
      uint32_t address, length;
      if (strncmp(text, "picture ", 8) == 0)
      {
         if (pictureCount < MAX_PICTURES && strspn(text + 8, "0123456789abcdef") == 16)
         {
            shown[pictureCount] = 0;
            pictures[pictureCount++] = ReadSum(text + 8);
         }
         continue;
      }

      if (strncmp(text, "record ", 7) == 0 || strncmp(text, "library ", 8) == 0)
      {
         const int isName = text[0] == 'r';
         const char* const value = text + (isName ? 7 : 8);
         text[strcspn(text, "\r\n")] = 0;
         snprintf(isName ? recording : library, isName ? sizeof(recording) : sizeof(library), "%s", value);
         continue;
      }

      if (strncmp(text, "program ", 8) == 0 || strncmp(text, "file ", 5) == 0)
      {
         const char* bytes = ReadHex(strchr(text, ' '), &address);
         if (markCount < MAX_MARKS && *bytes == ' ' && strspn(++bytes, "0123456789abcdef") == 2 * MARK_LENGTH)
         {
            Lock();
            marks[markCount].address = address;
            marks[markCount].isLoaded = text[0] == 'p';
            for (int index = 0; index < MARK_LENGTH; index++)
            {
               const char pair[3] = { bytes[2 * index], bytes[(2 * index) + 1], 0 };
               uint32_t value;
               ReadHex(pair, &value);
               marks[markCount].bytes[index] = (uint8_t)value;
            }
            markCount++;
            Unlock();
         }
         continue;
      }

      if (rangeCount == MAX_RANGES)
         continue;
      ReadHex(ReadHex(text, &address), &length);
      if (length == 0 || length > MAX_BYTES - total)
         continue;
      ranges[rangeCount].address = address;
      ranges[rangeCount++].length = length;
      total += length;
   }

   fclose(request);
   return output != NULL;
}

static char* AddName(char* at, const char* name)
{
   for (int index = 0; name != NULL && name[index] != 0 && index < MAX_NAME; index++)
      *at++ = name[index];
   *at++ = ' ';
   return at;
}

static void MSGPIAPI Look(void* unused)
{
   static const char digits[] = "0123456789abcdef";
   PinMAMEMachineStateMsg machine = { .version = 1 };
   (void)unused;

   // The host runs what is still waiting before it lets the plugin go, so this must not ask to be run again then.
   if (stopping)
      return;

   api->BroadcastMsg(endpoint, machineStateId, &machine);
   if (machine.rom != NULL)
   {
      uint8_t bytes[MAX_BYTES];
      if (!IsWanted(machine.game) && !IsWanted(machine.rom) && ++looks % LOOKS_BETWEEN_READS == 0)
         ReadRequest();

      const int answers = IsWanted(machine.game) || IsWanted(machine.rom);
      const uint64_t start = answers && markCount > 0 ? ProgramNow() : 0;
      char* at = AddName(AddName(line, machine.game), machine.rom);
      for (unsigned int range = 0; answers && range < rangeCount; range++)
      {
         PinMAMEReadMemoryMsg message = { .version = 1, .address = ranges[range].address, .size = ranges[range].length, .data = bytes };
         if (markCount == 0)
            api->BroadcastMsg(endpoint, readMemoryId, &message);
         else if (start != 0)
            message.read = (uint32_t)ReadOwn(start + ranges[range].address, bytes, ranges[range].length);
         for (uint32_t index = 0; index < ranges[range].length; index++)
         {
            const int known = index < message.read;
            *at++ = known ? digits[bytes[index] >> 4] : '-';
            *at++ = known ? digits[bytes[index] & 15] : '-';
         }
      }

      *at++ = '.';
      *at++ = '\n';
      *at = 0;

      FindSwitches(machine.rom);
      WriteSwitches();
      WritePictures();

      // The loudness moves a little all the time, which alone is no reason to write more often than once a second.
      const int soundIsDue = soundLooks++ % 10 == 0;
      if (soundIsDue)
         WriteSound();
      if (strcmp(line, last) != 0 || strcmp(switchLine, lastSwitchLine) != 0 || strcmp(pictureLine, lastPictureLine) != 0 || (soundIsDue && strcmp(soundLine, lastSoundLine) != 0))
      {
         WriteSound();
         rewind(output);
         fputs(line, output);
         fputs(switchLine, output);
         fputs(pictureLine, output);
         fputs(soundLine, output);
         fflush(output);
         strcpy(last, line);
         strcpy(lastSwitchLine, switchLine);
         strcpy(lastPictureLine, pictureLine);
         strcpy(lastSoundLine, soundLine);
      }
   }

   api->RunOnMainThread(endpoint, INTERVAL, Look, NULL);
}

EXPORT void MSGPIAPI VpxStudioLivePluginLoad(const uint32_t sessionId, const MsgPluginAPI* msgApi)
{
   LoadScript(sessionId, msgApi);
   looks = 0;
   recording[0] = library[0] = 0;
#ifdef _WIN32
   InitializeCriticalSection(&lock);
#endif
   if (!ReadRequest())
   {
#ifdef _WIN32
      DeleteCriticalSection(&lock);
#endif
      return;
   }

   api = msgApi;
   endpoint = sessionId;
   stopping = 0;
   last[0] = 0;
   lastSwitchLine[0] = 0;
   lastPictureLine[0] = 0;
   lastSoundLine[0] = 0;
   machineSoundKnown = 0;
   pieceSum = soundPeak = 0;
   pieceCount = soundLooks = 0;
   memset(piecesAt, 0, sizeof(piecesAt));
   memset(piecesPower, 0, sizeof(piecesPower));
   lastFrame = 0;
   lastPicture = 0;
   memset(lastLetters, 0, sizeof(lastLetters));
   switches = NULL;
   switchCount = 0;
   watching = watcherStops = 0;
   finding = finderStops = 0;
   stateSourcesId = api->GetMsgID(CTLPI_NAMESPACE, CTLPI_STATE_GET_SRC_MSG);
   sourcesChangedId = api->GetMsgID(CTLPI_NAMESPACE, CTLPI_STATE_ON_SRC_CHG_MSG);
   api->SubscribeMsg(endpoint, sourcesChangedId, OnSourcesChanged, NULL);
   machineIsMadeId = api->GetMsgID("VPX", "GetAPI:1");
   api->SubscribeMsg(endpoint, machineIsMadeId, OnMachineIsMade, NULL);
   machineStateId = api->GetMsgID(PMPI_NAMESPACE, PMPI_GET_MACHINE_STATE);
   readMemoryId = api->GetMsgID(PMPI_NAMESPACE, PMPI_READ_MEMORY);
   displaySourcesId = api->GetMsgID(CTLPI_NAMESPACE, CTLPI_DISPLAY_GET_SRC_MSG);
   letterSourcesId = api->GetMsgID(CTLPI_NAMESPACE, CTLPI_SEG_GET_SRC_MSG);
   audioSourcesId = api->GetMsgID(CTLPI_NAMESPACE, CTLPI_AUDIO_GET_SRC_MSG);
   audioUpdateId = api->GetMsgID(CTLPI_NAMESPACE, CTLPI_AUDIO_ON_UPDATE_MSG);
   api->SubscribeMsg(endpoint, audioUpdateId, OnSound, NULL);
   api->RunOnMainThread(endpoint, INTERVAL, Look, NULL);
   api->RunOnMainThread(endpoint, PICTURE_INTERVAL, LookAtDisplay, NULL);
}

EXPORT void MSGPIAPI VpxStudioLivePluginUnload(void)
{
   UnloadScript();
   if (api == NULL)
      return;

   stopping = 1;
   api->FlushPendingCallbacks(endpoint);
   api->UnsubscribeMsg(sourcesChangedId, OnSourcesChanged, NULL);
   api->UnsubscribeMsg(machineIsMadeId, OnMachineIsMade, NULL);
   api->UnsubscribeMsg(audioUpdateId, OnSound, NULL);
   Record(NULL);
   Lock();
   watcherStops = 1;
   finderStops = 1;
   Unlock();
   if (finding)
   {
#ifdef _WIN32
      WaitForSingleObject(finder, INFINITE);
      CloseHandle(finder);
#else
      pthread_join(finder, NULL);
#endif
   }
   if (watching)
   {
#ifdef _WIN32
      WaitForSingleObject(watcher, INFINITE);
      CloseHandle(watcher);
#else
      pthread_join(watcher, NULL);
#endif
   }
#ifdef _WIN32
   DeleteCriticalSection(&lock);
#endif
   api->ReleaseMsgID(displaySourcesId);
   api->ReleaseMsgID(letterSourcesId);
   api->ReleaseMsgID(stateSourcesId);
   api->ReleaseMsgID(sourcesChangedId);
   api->ReleaseMsgID(machineIsMadeId);
   api->ReleaseMsgID(machineStateId);
   api->ReleaseMsgID(readMemoryId);
   api->ReleaseMsgID(audioSourcesId);
   api->ReleaseMsgID(audioUpdateId);
   api = NULL;

   // What was heard up to the end is told as well.
   if (last[0] != 0)
   {
      WriteSound();
      rewind(output);
      fputs(last, output);
      fputs(lastSwitchLine, output);
      fputs(lastPictureLine, output);
      fputs(soundLine, output);
   }

   fclose(output);
   output = NULL;
}
