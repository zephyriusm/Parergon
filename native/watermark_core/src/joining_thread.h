#pragma once

#include <thread>
#include <type_traits>
#include <utility>

namespace watermark::core::detail {

// Keep worker resources alive until completion, including during unwinding.
// No stop request is needed by the finite row-processing tasks using this class.
class JoiningThread final {
public:
    template <class Function, class... Args>
        requires(!std::is_same_v<std::decay_t<Function>, JoiningThread>)
    explicit JoiningThread(Function &&function, Args &&...args)
        : _thread(std::forward<Function>(function), std::forward<Args>(args)...)
    {}

    ~JoiningThread()
    {
        if (_thread.joinable()) {
            _thread.join();
        }
    }

    JoiningThread(const JoiningThread &)            = delete;
    JoiningThread &operator=(const JoiningThread &) = delete;
    JoiningThread(JoiningThread &&)                 = delete;
    JoiningThread &operator=(JoiningThread &&)      = delete;

    void join()
    {
        _thread.join();
    }

private:
    std::thread _thread;
};

} // namespace watermark::core::detail
