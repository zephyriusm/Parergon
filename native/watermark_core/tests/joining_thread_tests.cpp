#include <atomic>
#include <cstdio>
#include <stdexcept>

#include "joining_thread.h"

namespace {

using watermark::core::detail::JoiningThread;

bool waits_on_scope_exit()
{
    std::atomic<int> result{0};
    {
        JoiningThread worker([&](int value) { result.store(value, std::memory_order_release); },
                             42);
    }
    return result.load(std::memory_order_acquire) == 42;
}

bool waits_during_exception_unwinding()
{
    std::atomic<bool> completed{false};
    try {
        JoiningThread worker([&] { completed.store(true, std::memory_order_release); });
        throw std::runtime_error("Expected test exception.");
    } catch (const std::runtime_error &) {
        return completed.load(std::memory_order_acquire);
    }
}

bool allows_explicit_join_before_scope_exit()
{
    std::atomic<bool> completed{false};
    {
        JoiningThread worker([&] { completed.store(true, std::memory_order_release); });
        worker.join();
        if (!completed.load(std::memory_order_acquire))
            return false;
    }
    // Reaching this point also verifies that destruction did not join twice.
    return true;
}

} // namespace

int main()
{
    if (!waits_on_scope_exit()) {
        std::fprintf(stderr, "Scope exit did not wait for the worker.\n");
        return 1;
    }
    if (!waits_during_exception_unwinding()) {
        std::fprintf(stderr, "Exception unwinding did not wait for the worker.\n");
        return 2;
    }
    if (!allows_explicit_join_before_scope_exit()) {
        std::fprintf(stderr, "Explicit join did not wait for the worker.\n");
        return 3;
    }
    return 0;
}
