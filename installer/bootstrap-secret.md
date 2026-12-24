# Unattended Full/Server bootstrap

Pass only the absolute path to a caller-owned temporary credential file in
`/WAREPROBOOTSTRAPSECRETFILE="C:\private\bootstrap.secret"`. Do not put the
password on the command line. Use a local non-reparse disk path, UTF-8
(optional BOM), a single password with no newline, at least 12 characters and
at most 72 UTF-8 bytes. Protect the file **before** writing the password:
disable ACL inheritance and allow access only to its trusted owner (the
installer account, SYSTEM or the local Administrators group) and those same
principals. No broad access grants.

Setup checks the input before SQL provisioning or machine configuration and
stages a separate private copy for this invocation. It neither rewrites,
re-permissions nor deletes the caller's input. The caller must delete its file
in a finally block on success, failure, cancellation or reboot-required exit.
Private staging is removed at exit. For a required restart, rerun Full setup
with a newly supplied protected file. Client installs and upgrades ignore this
parameter. Interactive fresh Full/Server installs still prompt for a password.
