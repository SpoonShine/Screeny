CC = gcc
CFLAGS = -O2 -std=c11
LDLIBS = -luser32 -lgdi32 -lshell32 -lwinmm -ladvapi32

.PHONY: all RegionRecorder
all RegionRecorder: RegionRecorder.exe

RegionRecorder.exe: RegionRecorder.c
	$(CC) $(CPPFLAGS) $(CFLAGS) -municode -mwindows $(LDFLAGS) -o $@ $< $(LDLIBS)
