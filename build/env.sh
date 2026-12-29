# Geliştirme ortamı: taşınabilir SDK ve kısa çıktı yolu
export ENO_ARTIFACTS="${ENO_ARTIFACTS:-$(cygpath -w "${TEMP:-/tmp}/enoptimizer-build")}" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
dn(){ "$HOME/.dotnet/dotnet.exe" "$@"; }
bld(){ dn build "$1" -c Release -clp:NoSummary 2>&1 | grep -E "error|warning CS" | sed -E 's/ \[C:.*$//; s/^.*[\\\/](src|tests|tools)[\\\/]/\1\//' | sort -u | head -${2:-50}; }
l10n(){ dn "$(cygpath -m "$ENO_ARTIFACTS")/bin/L10n/release_win-x64/L10n.dll" "$@"; }
