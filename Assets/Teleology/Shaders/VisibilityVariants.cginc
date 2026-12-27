#if defined(SD_HIZ_GRID) || defined(SD_HIZ_GRID_FIXED)
    #define SD_GRID 1
#endif
#if defined(SD_HIZ_FIXED) || defined(SD_HIZ_GRID_FIXED)
    #define SD_FIXED 1
#endif
#if defined(SD_GRID) || defined(SD_FIXED)
    #define SD_HIZ 1
#endif
