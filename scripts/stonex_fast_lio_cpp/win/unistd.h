#pragma once

#include <chrono>
#include <thread>

inline void usleep(unsigned microseconds)
{
    std::this_thread::sleep_for(std::chrono::microseconds(microseconds));
}
