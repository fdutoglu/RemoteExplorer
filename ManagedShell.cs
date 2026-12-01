using System.Diagnostics;

namespace RemoteExplorer;

// Optional Bash integration. No PTY input is sent: paths are data in a private
// per-session mailbox. A shell-side hook applies them only at a prompt.
// Existing shell profiles are read, never modified. Unsupported shells use normal routing.
public sealed class ManagedShell
{
    public string Id { get; } = Guid.NewGuid().ToString("N");
    public string DirectoryPath => "/tmp/remote-explorer-shell-" + Id;
    public string Host { get; }
    readonly SemaphoreSlim requests=new(1,1);
    public ManagedShell(string host) { OpenSsh.ValidateHost(host); Host=host; }

    // Bash 5.1+ PS0 runs before execution, so the idle flag is absent while commands run.
    // WINCH is nonfatal even if the shell has exited/replaced its trap. The sender checks
    // the unique rcfile in the target process argv; the handler checks idle again.
    internal const string BashRc = """
        # Session-only shell integration. This file is removed when the shell exits.
        __rex_dir=$REX_SHELL_DIR
        __rex_start=$REX_SHELL_START
        unset REX_SHELL_DIR REX_SHELL_START
        if [[ -r ~/.bashrc ]]; then source ~/.bashrc; fi
        builtin cd -- "$__rex_start" || return
        __rex_cleanup() {
            command rm -f -- "$__rex_dir/idle" "$__rex_dir/ready" "$__rex_dir/request" "$__rex_dir/applying" "$__rex_dir/ack" "$__rex_dir/rc"
            command rmdir -- "$__rex_dir" 2>/dev/null || :
        }
        # Do not replace profile-installed signal/exit handlers or readonly prompts.
        if [[ -n $(trap -p WINCH) || -n $(trap -p EXIT) ]] || [[ $(declare -p PS0 2>/dev/null) =~ ^declare\ -[a-zA-Z]*r || $(declare -p PS2 2>/dev/null) =~ ^declare\ -[a-zA-Z]*r || $(declare -p PROMPT_COMMAND 2>/dev/null) =~ ^declare\ -[a-zA-Z]*r ]] || ! shopt -q promptvars; then
            printf '\nRemote Explorer: shell integration unavailable; existing profile hooks preserved.\n'
            __rex_cleanup
            return
        fi
        __rex_report() {
            local LC_ALL=C s=$PWD out='' c i
            for ((i=0;i<${#s};i++)); do
                c=${s:i:1}
                case "$c" in [a-zA-Z0-9/._~-]) out+=$c;; *) printf -v c '%%%02X' "'$c"; out+=$c;; esac
            done
            printf '\033]7;file://localhost%s\007' "$out"
        }
        __rex_apply() {
            local req expiry target result=failed
            [[ -f "$__rex_dir/request" ]] || return 0
            command mv -f -- "$__rex_dir/request" "$__rex_dir/applying" 2>/dev/null || return 0
            if { IFS= read -r req && IFS= read -r expiry && IFS= read -r target; } < "$__rex_dir/applying" && [[ $req =~ ^[a-f0-9]{32}$ && $expiry =~ ^[0-9]{1,12}$ && $target == /* ]]; then
                if (( EPOCHSECONDS <= 10#$expiry )) && builtin cd -- "$target"; then result=applied; fi
                printf '%s %s\n' "$req" "$result" > "$__rex_dir/ack"
            fi
            command rm -f -- "$__rex_dir/applying"
            __rex_report
        }
        __rex_prompt() {
            : > "$__rex_dir/idle"
            __rex_apply
            __rex_report
            printf '%s\n' "$BASHPID" > "$__rex_dir/idle"
        }
        __rex_winch() {
            # Signals during a foreground command are not permission to change cwd.
            [[ -s "$__rex_dir/idle" && -f "$__rex_dir/request" ]] || return 0
            __rex_apply
        }
        trap '__rex_cleanup' EXIT
        trap '__rex_winch' WINCH
        # Preserve the user's prompt hooks. PS0 clears the idle marker before a command.
        PROMPT_COMMAND=( "${PROMPT_COMMAND[@]}" '__rex_prompt' )
        PS0='$(: > "$__rex_dir/idle")'${PS0-}
        PS2='$(: > "$__rex_dir/idle")'${PS2-}
        printf '%s\n' "$BASHPID" > "$__rex_dir/ready"
        """;

    public string LaunchCommand(string folder) {
        ValidatePath(folder);
        var dir=OpenSsh.Quote(DirectoryPath);
        // The remote login shell executes the wrapper, as for normal SSH commands.
        // If it is not Bash, preserve it instead of silently switching shells.
        return "cd -- "+OpenSsh.Quote(folder)+" || exit 1; " +
            "case \"${SHELL##*/}\" in bash) ;; *) exec \"${SHELL:-/bin/sh}\" -l;; esac; " +
            "if ! \"$SHELL\" -c '(( BASH_VERSINFO[0] > 5 || (BASH_VERSINFO[0] == 5 && BASH_VERSINFO[1] >= 1) ))'; then exec \"$SHELL\" -l; fi; " +
            "d="+dir+"; (umask 077; mkdir -- \"$d\" && printf '%s\\n' "+OpenSsh.Quote(BashRc)+" > \"$d/rc\") || exit 1; " +
            "REX_SHELL_DIR=\"$d\" REX_SHELL_START=\"$PWD\" exec \"$SHELL\" --rcfile \"$d/rc\" -i";
    }
    public string[] Arguments(string folder) {
        var args=TerminalLauncher.Arguments(Host,folder);
        args[^1]=LaunchCommand(folder);
        return args;
    }
    static void ValidatePath(string path) {
        if(!path.StartsWith('/')||path.Any(char.IsControl))throw new IOException("Shell synchronization requires an absolute directory without control characters.");
    }
    // The request is a path, not a shell program. If the shell is busy or no longer
    // supports integration, return without modifying its input or sending a signal.
    public string RequestCommand(string path,string requestId) {
        ValidatePath(path);
        if(requestId.Length!=32||requestId.Any(c=>!((c>='0'&&c<='9')||(c>='a'&&c<='f'))))throw new ArgumentException("Invalid request ID.");
        return "d="+OpenSsh.Quote(DirectoryPath)+"; req="+OpenSsh.Quote(requestId)+"; target="+OpenSsh.Quote(path)+"; "+RequestBody;
    }
    internal const string RequestBody = """
        if [ ! -f "$d/ready" ]; then printf 'unavailable\n'; exit 0; fi
        if [ ! -s "$d/idle" ]; then printf 'busy\n'; exit 0; fi
        IFS= read -r pid < "$d/ready" || { printf 'unavailable\n'; exit 0; }
        case "$pid" in ''|*[!0-9]*|0|1) printf 'unavailable\n'; exit 0;; esac
        IFS= read -r idle < "$d/idle" || { printf 'busy\n'; exit 0; }
        [ "$idle" = "$pid" ] || { printf 'busy\n'; exit 0; }
        args=$(ps -p "$pid" -o args= 2>/dev/null) || { printf 'unavailable\n'; exit 0; }
        case "$args" in *"$d/rc"*) ;; *) printf 'unavailable\n'; exit 0;; esac
        groups=$(ps -p "$pid" -o pgid= -o tpgid= 2>/dev/null) || { printf 'unavailable\n'; exit 0; }
        set -- $groups
        if [ "$#" -ne 2 ] || [ "$1" != "$2" ]; then printf 'busy\n'; exit 0; fi
        now=$(date +%s) || exit 1
        tmp="$d/request.$req"
        (umask 077; printf '%s\n%s\n%s\n' "$req" "$((now+2))" "$target" > "$tmp") || exit 1
        mv -f -- "$tmp" "$d/request" || exit 1
        # Recheck idle after publishing. If a command started, let its next prompt
        # handle this request; never write bytes into the foreground application.
        if [ -s "$d/idle" ]; then kill -WINCH "$pid" 2>/dev/null || :; fi
        i=0
        while [ "$i" -lt 15 ]; do
            if [ -f "$d/ack" ]; then
                IFS=' ' read -r ack result < "$d/ack" || :
                if [ "$ack" = "$req" ]; then printf '%s\n' "$result"; exit 0; fi
            fi
            i=$((i+1)); sleep 0.1
        done
        # Do not let a failed/expired request unexpectedly change a later prompt.
        if [ -f "$d/request" ]; then
            IFS= read -r pending < "$d/request" || :
            if [ "$pending" = "$req" ]; then rm -f -- "$d/request"; fi
        fi
        printf 'unconfirmed\n'
        """;

    public async Task<bool> SupportsAsync(CancellationToken ct) {
        var command="case \"${SHELL##*/}\" in bash) if \"$SHELL\" -c '(( BASH_VERSINFO[0] > 5 || (BASH_VERSINFO[0] == 5 && BASH_VERSINFO[1] >= 1) ))'; then printf 'supported\\n'; else printf 'unsupported\\n'; fi;; *) printf 'unsupported\\n';; esac";
        var result=await ExecuteAsync(command,ct);
        return result switch { "supported"=>true,"unsupported"=>false,_=>throw new IOException("Could not determine shell synchronization support.") };
    }
    public async Task<string> RequestAsync(string path,CancellationToken ct) {
        await requests.WaitAsync(ct);
        try{return await ExecuteAsync(RequestCommand(path,Guid.NewGuid().ToString("N")),ct);}
        finally{requests.Release();}
    }
    internal async Task<bool> SessionExistsAsync(CancellationToken ct) {
        var result=await ExecuteAsync("if [ -e "+OpenSsh.Quote(DirectoryPath)+" ]; then printf 'present\\n'; else printf 'absent\\n'; fi",ct);
        return result switch { "present"=>true,"absent"=>false,_=>throw new IOException("Could not confirm shell session cleanup.") };
    }
    async Task<string> ExecuteAsync(string command,CancellationToken ct) {
        var info=OpenSsh.StartInfo(Host);
        info.ArgumentList.Add(Host);
        // Explicit POSIX sh for the mailbox protocol; no remote executable is installed.
        info.ArgumentList.Add("sh -c "+OpenSsh.Quote(command));
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(8));
        using var process=Process.Start(info)??throw new IOException("Cannot request shell directory.");
        process.StandardInput.Close();var output=process.StandardOutput.ReadToEndAsync(timeout.Token);var error=process.StandardError.ReadToEndAsync(timeout.Token);
        using var cancel=timeout.Token.Register(()=>{try{process.Kill(true);}catch{}});
        await process.WaitForExitAsync(timeout.Token);await Task.WhenAll(output,error);
        if(process.ExitCode!=0)throw new IOException("Shell directory request failed: "+await error);
        var result=(await output).Trim();
        return result is "applied" or "failed" or "busy" or "unavailable" or "unconfirmed" or "supported" or "unsupported" or "present" or "absent"?result:"unconfirmed";
    }
}
