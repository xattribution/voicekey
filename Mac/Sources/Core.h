#pragma once
#include <stdint.h>
typedef struct {
    int (*open_mic)(void); void (*close_mic)(void);
    int64_t (*target)(void); int (*arrows)(void);
    int (*step)(int64_t window, int move, int count, const char *text);
    void (*changed)(void); void (*failed)(const char *); void (*needed)(void); void (*log)(const char *);
} vk_calls;
void vk_init(const char *home, const char *contents, const vk_calls *calls);
void vk_start(void);
void vk_settings(int clean_up, const char *words);
void vk_key(int down);
void vk_touched(void);
void vk_heard(const float *pcm, int count);
int vk_mode(void);
float vk_level(void);
int64_t vk_model_size(void);
int vk_model_here(void);
void vk_fetch(void (*at)(double), void (*end)(const char *));
int vk_selftest(const char *wav);
