/* Loads the real 32-bit lbadblock.dll and exercises every export. Built with i686-w64-mingw32-gcc, run under Wine.
   usage: dlltest.exe lbadblock.dll lists.txt resources.json */
#include <windows.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
typedef char* (__cdecl *F_ver)(void);
typedef void* (__cdecl *F_new)(const char*);
typedef void* (__cdecl *F_deser)(const unsigned char*, size_t);
typedef unsigned char* (__cdecl *F_ser)(void*, size_t*);
typedef void (__cdecl *F_freeb)(unsigned char*, size_t);
typedef int (__cdecl *F_res)(void*, const char*);
typedef int (__cdecl *F_sb)(void*, const char*, const char*, const char*);
typedef char* (__cdecl *F_chk)(void*, const char*, const char*, const char*);
typedef char* (__cdecl *F_cos)(void*, const char*);
typedef char* (__cdecl *F_hid)(void*, const char*, const char*, const char*);
typedef void (__cdecl *F_frees)(char*);
typedef void (__cdecl *F_freee)(void*);
static char* slurp(const char* p) { FILE* f = fopen(p, "rb"); if (!f) return NULL; fseek(f, 0, SEEK_END); long n = ftell(f); fseek(f, 0, SEEK_SET); char* b = malloc(n + 1); fread(b, 1, n, f); b[n] = 0; fclose(f); return b; }
static int fails = 0;
#define CHECK(c, msg) do { if (c) printf("ok   %s\n", msg); else { printf("FAIL %s\n", msg); fails++; } } while (0)
int main(int argc, char** argv) {
  HMODULE h = LoadLibraryA(argv[1]); if (!h) { printf("FAIL LoadLibrary %lu\n", GetLastError()); return 2; }
  #define GET(T, n) T n = (T)GetProcAddress(h, #n); if (!n) { printf("FAIL missing %s\n", #n); return 2; }
  GET(F_ver, lb_version) GET(F_new, lb_engine_new) GET(F_deser, lb_engine_deserialize) GET(F_ser, lb_engine_serialize) GET(F_freeb, lb_free_bytes)
  GET(F_res, lb_engine_use_resources) GET(F_sb, lb_should_block) GET(F_chk, lb_check) GET(F_cos, lb_cosmetic) GET(F_hid, lb_hidden_selectors)
  GET(F_frees, lb_free_string) GET(F_freee, lb_engine_free)
  char* v = lb_version(); printf("version: %s\n", v); lb_free_string(v);
  char* lists = slurp(argv[2]); char* res = slurp(argv[3]);
  CHECK(lists && res, "read lists + resources");
  DWORD t0 = GetTickCount();
  void* e = lb_engine_new(lists);
  printf("build: %lu ms\n", GetTickCount() - t0);
  CHECK(e != NULL, "engine built from list text");
  int n = lb_engine_use_resources(e, res); printf("resources: %d\n", n); CHECK(n > 200, "scriptlet/redirect resources loaded");
  CHECK(lb_should_block(e, "https://securepubads.g.doubleclick.net/tag/js/gpt.js", "https://www.bbc.co.uk/news", "script") >= 1, "doubleclick gpt.js blocked (or redirected to the gpt stub)");
  CHECK(lb_should_block(e, "https://www.youtube.com/pagead/adview?x=1", "https://www.youtube.com/watch?v=1", "xmlhttprequest") >= 1, "youtube pagead blocked");
  CHECK(lb_should_block(e, "https://i.ytimg.com/vi/x/hq.jpg", "https://www.youtube.com/", "image") == 0, "ytimg thumbnail allowed");
  CHECK(lb_should_block(e, "https://code.jquery.com/jquery-3.7.1.min.js", "https://example.com/", "script") == 0, "jquery allowed");
  int r2 = lb_should_block(e, "https://googleads.g.doubleclick.net/pagead/id", "https://www.youtube.com/watch?v=1", "xmlhttprequest");
  char* cj = lb_check(e, "https://googleads.g.doubleclick.net/pagead/id", "https://www.youtube.com/watch?v=1", "xmlhttprequest");
  printf("redirect case: code %d %s\n", r2, cj); CHECK(r2 == 2 && strstr(cj, "data:") != NULL, "redirect body returned"); lb_free_string(cj);
  char* cos = lb_cosmetic(e, "https://www.youtube.com/watch?v=dQw4w9WgXcQ");
  printf("youtube cosmetic: %u bytes\n", (unsigned)strlen(cos));
  CHECK(strstr(cos, "jsonPrune") != NULL || strstr(cos, "json-prune") != NULL, "youtube injected_script has json-prune scriptlet");
  CHECK(strstr(cos, "adPlacements") != NULL, "youtube scriptlets target adPlacements");
  CHECK(strstr(cos, "ytd-ad-slot-renderer") != NULL, "youtube hide selectors include ad slots");
  lb_free_string(cos);
  char* hid = lb_hidden_selectors(e, "[\"adsbygoogle\",\"ad-banner\",\"content\"]", "[\"ad_wrapper\",\"main\"]", "[]");
  printf("generic hidden: %.200s\n", hid); CHECK(strlen(hid) > 4, "generic class/id selectors"); lb_free_string(hid);
  size_t len = 0; unsigned char* ser = lb_engine_serialize(e, &len); printf("serialized: %u bytes\n", (unsigned)len);
  CHECK(len > 1000000, "engine serialized");
  t0 = GetTickCount();
  void* e2 = lb_engine_deserialize(ser, len); printf("deserialize: %lu ms\n", GetTickCount() - t0);
  CHECK(e2 != NULL, "engine deserialized");
  lb_engine_use_resources(e2, res);
  CHECK(lb_should_block(e2, "https://securepubads.g.doubleclick.net/tag/js/gpt.js", "https://www.bbc.co.uk/news", "script") >= 1, "deserialized engine blocks gpt.js");
  char* cos2 = lb_cosmetic(e2, "https://www.youtube.com/watch?v=1"); CHECK(strstr(cos2, "adPlacements") != NULL, "deserialized engine has youtube scriptlets"); lb_free_string(cos2);
  CHECK(lb_engine_deserialize((const unsigned char*)"garbage", 7) == NULL, "garbage cache rejected (null, no crash)");
  lb_free_bytes(ser, len);
  t0 = GetTickCount(); int blocked = 0;
  for (int i = 0; i < 20000; i++) { char u[256]; sprintf(u, "https://www.example.com/static/app%d.js?v=%d", i % 50, i); blocked += lb_should_block(e2, u, "https://www.example.com/", "script"); }
  printf("20000 checks: %lu ms\n", GetTickCount() - t0);
  lb_engine_free(e); lb_engine_free(e2);
  printf("%s (%d failures)\n", fails ? "FAILED" : "ALL OK", fails);
  return fails ? 1 : 0;
}
