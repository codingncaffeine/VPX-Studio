// license:GPLv3+

// Tells VPX Studio what is in a machine's memory while its table is being played. It only reads, and it does nothing
// at all unless VPX Studio started the table: only then is there a file that says what to read and where to write it.
//
// The first line of that file is the path of the file to write, and the second the ROM it asks about. Each line after
// them is an address and a length, in hex. When another ROM runs, only the names are written, and the file is read again
// now and then: a table can choose its ROM itself, and VPX Studio asks about the right one once it knows the name.
// Whenever a byte changes, the output is written over with one line: the machine's name, its ROM's, then all the bytes
// in hex, with -- for one that can't be read. A full stop ends the line.
//
// It is plain C, so that the built file runs on systems older than the one it was built on.

#include "plugins/MsgPlugin.h"
#include "PinMAMEPlugin.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#ifdef _WIN32
#include <windows.h>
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

static const MsgPluginAPI* api;
static uint32_t endpoint;
static unsigned int machineStateId, readMemoryId;
static struct { uint32_t address, length; } ranges[MAX_RANGES];
static unsigned int rangeCount;
static FILE* output;
static char line[(2 * MAX_BYTES) + (2 * MAX_NAME) + 8], last[sizeof(line)];
static char wanted[MAX_NAME + 1];
static int stopping, looks;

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

static int ReadRequest(void)
{
   FILE* const request = OpenRequest();
   char text[2048];
   uint32_t total = 0;
   if (request == NULL)
      return 0;

   rangeCount = 0;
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

   while (output != NULL && rangeCount < MAX_RANGES && fgets(text, sizeof(text), request) != NULL)
   {
      uint32_t address, length;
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
      char* at = AddName(AddName(line, machine.game), machine.rom);
      for (unsigned int range = 0; answers && range < rangeCount; range++)
      {
         PinMAMEReadMemoryMsg message = { .version = 1, .address = ranges[range].address, .size = ranges[range].length, .data = bytes };
         api->BroadcastMsg(endpoint, readMemoryId, &message);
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
      if (strcmp(line, last) != 0)
      {
         rewind(output);
         fputs(line, output);
         fflush(output);
         strcpy(last, line);
      }
   }

   api->RunOnMainThread(endpoint, INTERVAL, Look, NULL);
}

EXPORT void MSGPIAPI VpxStudioLivePluginLoad(const uint32_t sessionId, const MsgPluginAPI* msgApi)
{
   looks = 0;
   if (!ReadRequest())
      return;

   api = msgApi;
   endpoint = sessionId;
   stopping = 0;
   last[0] = 0;
   machineStateId = api->GetMsgID(PMPI_NAMESPACE, PMPI_GET_MACHINE_STATE);
   readMemoryId = api->GetMsgID(PMPI_NAMESPACE, PMPI_READ_MEMORY);
   api->RunOnMainThread(endpoint, INTERVAL, Look, NULL);
}

EXPORT void MSGPIAPI VpxStudioLivePluginUnload(void)
{
   if (api == NULL)
      return;

   stopping = 1;
   api->FlushPendingCallbacks(endpoint);
   api->ReleaseMsgID(machineStateId);
   api->ReleaseMsgID(readMemoryId);
   api = NULL;
   fclose(output);
   output = NULL;
}
