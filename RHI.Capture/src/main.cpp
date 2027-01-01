#include "commands.h"

namespace cap {
struct Security {
    wstring sid;
    PSECURITY_DESCRIPTOR descriptor = nullptr;
    SECURITY_ATTRIBUTES sa{sizeof(sa), nullptr, FALSE};
    Security() {
        Handle token;
        if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &token.h))
            check_hresult(HRESULT_FROM_WIN32(GetLastError()));
        DWORD n = 0;
        GetTokenInformation(token, TokenUser, nullptr, 0, &n);
        Bytes bytes(n);
        if (!GetTokenInformation(token, TokenUser, bytes.data(), n, &n))
            check_hresult(HRESULT_FROM_WIN32(GetLastError()));
        LPWSTR value = nullptr;
        if (!ConvertSidToStringSidW(reinterpret_cast<TOKEN_USER *>(bytes.data())->User.Sid, &value))
            check_hresult(HRESULT_FROM_WIN32(GetLastError()));
        sid = value;
        LocalFree(value);
        auto acl = L"D:P(A;;GA;;;" + sid + L")";
        if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(acl.c_str(), SDDL_REVISION_1, &descriptor,
                                                                  nullptr))
            check_hresult(HRESULT_FROM_WIN32(GetLastError()));
        sa.lpSecurityDescriptor = descriptor;
    }
    ~Security() { LocalFree(descriptor); }
};
struct Pipe {
    Handle server, event{CreateEventW(nullptr, TRUE, FALSE, nullptr)};
    Pipe(const wstring &name, SECURITY_ATTRIBUTES *sa, bool first) {
        server.h = CreateNamedPipeW(
            name.c_str(), PIPE_ACCESS_DUPLEX | FILE_FLAG_OVERLAPPED | (first ? FILE_FLAG_FIRST_PIPE_INSTANCE : 0),
            PIPE_TYPE_BYTE | PIPE_READMODE_BYTE | PIPE_WAIT | PIPE_REJECT_REMOTE_CLIENTS, 4, 65536, 65536, 0, sa);
        if (server.h == INVALID_HANDLE_VALUE || !event.h)
            check_hresult(HRESULT_FROM_WIN32(GetLastError()));
    }
    enum class Op {
        connect,
        read,
        write
    };
    DWORD io(stop_token stop, Op op, char *buf = nullptr, DWORD len = 0) {
        OVERLAPPED ov{};
        ov.hEvent = event;
        ResetEvent(event);
        DWORD n = 0;
        BOOL ok = op == Op::connect ? ConnectNamedPipe(server, &ov)
                  : op == Op::read  ? ReadFile(server, buf, len, &n, &ov)
                                    : WriteFile(server, buf, len, &n, &ov);
        if (ok)
            return op == Op::connect ? 1 : n;
        DWORD err = GetLastError();
        if (op == Op::connect && err == ERROR_PIPE_CONNECTED)
            return 1;
        if (err != ERROR_IO_PENDING)
            return 0;
        int waits = 0;
        while (WaitForSingleObject(event, 50) == WAIT_TIMEOUT) {
            if (stop.stop_requested() || (op == Op::write && ++waits > 40)) {
                CancelIoEx(server, &ov);
                GetOverlappedResult(server, &ov, &n, TRUE);
                return 0;
            }
        }
        return GetOverlappedResult(server, &ov, &n, TRUE) ? (op == Op::connect ? 1 : n) : 0;
    }
    void serve(stop_token stop, Commands &commands, atomic<bool> &finished) {
        cap::Apartment apartment;
        while (!stop.stop_requested() && io(stop, Op::connect)) {
            string input;
            char buf[4096];
            while (!stop.stop_requested()) {
                auto n = io(stop, Op::read, buf, sizeof(buf));
                if (!n)
                    break;
                input.append(buf, n);
                bool close = false;
                for (;;) {
                    size_t end = input.find('\n');
                    if (end == string::npos && input.size() <= 65536)
                        break;
                    string out;
                    try {
                        require(end <= 65536, L"Request exceeds 64 KiB");
                        JsonObject request;
                        auto raw = input.substr(0, end);
                        require(MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, raw.data(), int(raw.size()),
                                                    nullptr, 0) > 0 &&
                                    JsonObject::TryParse(winrt::to_hstring(raw), request),
                                L"Expected a JSON object");
                        out = line(commands.dispatch(request));
                    } catch (...) {
                        out = line(failure(caught()));
                    }
                    if (!io(stop, Op::write, out.data(), DWORD(out.size()))) {
                        close = true;
                        break;
                    }
                    if (end > 65536 || commands.quitting) {
                        close = true;
                        break;
                    }
                    input.erase(0, end + 1);
                }
                if (close) {
                    Sleep(50);
                    break;
                }
            }
            DisconnectNamedPipe(server);
            if (commands.quitting) {
                finished = true;
                break;
            }
        }
    }
};
int runServer(wstring name, DWORD parent) {
    Security security;
    if (name.empty())
        name = L"RHI_Capture_" + security.sid;
    require(name.find_first_of(L"\\/") == wstring::npos && name.size() <= 240, L"Expected short pipe name");
    Handle process(parent ? OpenProcess(SYNCHRONIZE, FALSE, parent) : nullptr);
    if (parent && !process.h) {
        if (GetLastError() == ERROR_INVALID_PARAMETER)
            return 0;
        check_hresult(HRESULT_FROM_WIN32(GetLastError()));
    }
    Commands commands;
    atomic<bool> finished = false;
    vector<unique_ptr<Pipe>> pipes;
    vector<jthread> workers;
    for (int i = 0; i < 4; i++)
        pipes.push_back(make_unique<Pipe>(L"\\\\.\\pipe\\" + name, &security.sa, i == 0));
    for (auto &p : pipes)
        workers.emplace_back([&, ptr = p.get()](stop_token token) {
            try {
                ptr->serve(token, commands, finished);
            } catch (...) {
                logError(caught());
                finished = true;
            }
        });
    jthread watchdog;
    if (parent)
        watchdog = jthread([&](stop_token stop) {
            while (!stop.stop_requested()) {
                if (WaitForSingleObject(process, 50) != WAIT_TIMEOUT) {
                    finished = true;
                    return;
                }
            }
        });
    while (!finished)
        Sleep(10);
    for (auto &w : workers)
        w.request_stop();
    workers.clear();
    commands.shutdown();
    return 0;
}
int cli(int argc, wchar_t **argv) {
    wstring name;
    DWORD pid = 0;
    int seconds = 0;
    JsonObject r;
    auto parse = [](const wstring &s) {
        wchar_t *end;
        auto v = wcstoll(s.c_str(), &end, 10);
        require(!s.empty() && !*end && v > 0 && v <= UINT32_MAX, L"Invalid CLI number");
        return DWORD(v);
    };
    for (int i = 1; i < argc; i++) {
        wstring arg = argv[i];
        auto value = [&]() -> wstring {
            require(++i < argc, L"Missing CLI argument");
            return argv[i];
        };
        if (arg == L"--capabilities") {
            cout << line(capabilities());
            return 0;
        } else if (arg == L"--test-record") {
            auto n = parse(value());
            require(n <= 86400);
            seconds = int(n);
            put(r, L"outputPath", value());
        } else if (arg == L"--pipe")
            name = value();
        else if (arg == L"--parent-pid")
            pid = parse(value());
        else if (arg == L"--capture-method")
            put(r, L"captureMethod", value());
        else if (arg == L"--codec")
            put(r, L"codec", value());
        else if (arg == L"--hdr")
            put(r, L"hdrMode", value());
        else if (arg == L"--fps")
            put(r, L"fps", parse(value()));
        else if (arg == L"--bitrate")
            put(r, L"bitrateMbps", parse(value()));
        else if (arg == L"--no-audio")
            put(r, L"captureAudio", false);
        else
            fail(L"bad_request", L"Unknown CLI flag");
    }
    if (!seconds)
        return runServer(name, pid);
    Session s(options(r, false), false, seconds);
    s.worker.join();
    s.verify();
    cout << line(withPerformance(summary(s.o.path, s.summary, s.fmt.hdr, s.dropped.load()), s));
    return 0;
}
} // namespace cap
int wmain(int argc, wchar_t **argv) {
    cap::Apartment apartment;
    int result = 1;
    try {
        winrt::check_hresult(MFStartup(MF_VERSION));
        result = cap::cli(argc, argv);
    } catch (...) {
        std::cout << cap::line(cap::failure(cap::caught()));
    }
    MFShutdown();
    return result;
}
