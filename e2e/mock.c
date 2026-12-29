#include <stdint.h>
#include <string.h>
#include <stdlib.h>
#include <stdio.h>
#include <stdbool.h>
#define X __declspec(dllexport)
typedef struct{uint32_t app;uint64_t id;int res;}R; typedef struct{int u;int id;void*p;int n;}CB;
/* big: outdated. notInstalled: current, not in Mods. small: current. */
static uint64_t ids[3]={1499447796ULL,1666118469ULL,1512569678ULL}; static uint32_t ts[3]={1000,4000000000u,4000000000u};
static uint64_t cur; static int ci,polls,sent; static R r;
static int need(){char*e=getenv("MOCK_POLLS");return e?atoi(e):8;}
static int ix(uint64_t i){for(int k=0;k<3;k++)if(ids[k]==i)return k;return 0;}
X int SteamAPI_InitFlat(char*e){char*a=getenv("SteamAppId");if(!a||strcmp(a,"435150")){strcpy(e,"no app id");return 1;}
 char p[600];sprintf(p,"%s\\updated.txt",getenv("MOCK_DIR"));FILE*f=fopen(p,"r");if(f){ts[0]=4000000000u;fclose(f);}return 0;}
X void SteamAPI_Shutdown(){fprintf(stderr,"mock shutdown\n");}
X int SteamAPI_GetHSteamPipe(){return 1;} X void SteamAPI_ManualDispatch_Init(){}
X void SteamAPI_ManualDispatch_RunFrame(int p){polls++;}
X bool SteamAPI_ManualDispatch_GetNextCallback(int p,CB*c){
 if(!cur||sent||polls<need())return 0; sent=1; char b[1500];
 sprintf(b,"copy /y \"%s\\staging\\*.pak\" \"%s\\workshop\\%llu\\\" >nul && echo x> \"%s\\updated.txt\"",getenv("MOCK_DIR"),getenv("MOCK_DIR"),cur,getenv("MOCK_DIR"));
 int rc=system(b); fprintf(stderr,"mock copy rc=%d\n",rc); ts[ci]=4000000000u; r=(R){435150,cur,1};*c=(CB){1,3406,&r,sizeof r};return 1;}
X void SteamAPI_ManualDispatch_FreeLastCallback(int p){}
X void* SteamAPI_SteamUser_v023(){return (void*)1;} X bool SteamAPI_ISteamUser_BLoggedOn(void*s){return 1;}
X void* SteamAPI_SteamUGC_v021(){return (void*)1;}
X uint32_t SteamAPI_ISteamUGC_GetNumSubscribedItems(void*s,bool b){return 3;}
X uint32_t SteamAPI_ISteamUGC_GetSubscribedItems(void*s,uint64_t*o,uint32_t n,bool b){memcpy(o,ids,sizeof ids);return 3;}
X uint32_t SteamAPI_ISteamUGC_GetItemState(void*s,uint64_t i){return 5;}
X bool SteamAPI_ISteamUGC_GetItemInstallInfo(void*s,uint64_t i,uint64_t*z,char*f,uint32_t n,uint32_t*t){*z=1;*t=ts[ix(i)];strcpy(f,"x");return 1;}
X bool SteamAPI_ISteamUGC_GetItemDownloadInfo(void*s,uint64_t i,uint64_t*d,uint64_t*t){*t=1300000000ULL;*d=*t*(polls>need()?need():polls)/need();return 1;}
X bool SteamAPI_ISteamUGC_DownloadItem(void*s,uint64_t i,bool h){cur=i;ci=ix(i);polls=sent=0;return h;}
