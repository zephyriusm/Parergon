#include "updater_core.h"

#include <filesystem>
#include <vector>

#ifdef _WIN32
int wmain(int argc, wchar_t *argv[])
{
    std::vector<std::filesystem::path::string_type> args;
    if (argc > 1) {
        args.reserve(static_cast<std::size_t>(argc - 1));
        for (int i = 1; i < argc; ++i) {
            args.emplace_back(argv[i]);
        }
    }

    return parergon::updater::run_updater(args);
}
#else
int main(int argc, char *argv[])
{
    std::vector<std::filesystem::path::string_type> args;
    if (argc > 1) {
        args.reserve(static_cast<std::size_t>(argc - 1));
        for (int i = 1; i < argc; ++i) {
            args.emplace_back(argv[i]);
        }
    }

    return parergon::updater::run_updater(args);
}
#endif
