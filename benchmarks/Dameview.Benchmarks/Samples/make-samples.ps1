# Generates the benchmark samples in this folder from their CC0 sources (see README.md).
# Needs ffmpeg (with libwebp and libaom) and cjxl on the PATH. Encoders change their output
# between versions, so results from before and after rerunning this may not compare.

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$sources = @(
    @{
        Name = 'butterfly.jpg'
        Url = 'https://upload.wikimedia.org/wikipedia/commons/2/20/Agraulis_vanillae_at_Isla_Margarita.jpg'
        Sha256 = '04c47c24d08d713222691350748206f79cbbf40b14ce0833110c13f495b39b40'
    }
    @{
        Name = 'rio.jpg'
        Url = 'https://upload.wikimedia.org/wikipedia/commons/0/04/Rio_de_Janeiro_skyline_and_Sugarloaf_Mountain_at_sunset%2C_Brazil_3.jpg'
        Sha256 = 'c3b18c9ff8b5f381e07ca6abd1cc62b4691ffa50afafa60a95821c07ac94832b'
    }
    @{
        Name = 'gears.gif'
        Url = 'https://upload.wikimedia.org/wikipedia/commons/e/e3/Unnecessarily_complicated_gears_a.gif'
        Sha256 = 'c24f4a8b3c8994c28b3cc8eded09b97011c1e088f85b8cbd1194b21589476359'
    }
    @{
        Name = 'pixel7pro.dng'
        Url = 'https://raw.pixls.us/getfile.php/6168/nice/Google%20-%20Pixel%207%20Pro%20-%2016bit%20(4:3).dng'
        Sha256 = '6b921558944db5fdb4f1c63dc64919b6666ef700857a187e18500099c6e7c6c6'
    }
)

$cache = Join-Path ([IO.Path]::GetTempPath()) 'Dameview.Benchmarks.sources'
New-Item -ItemType Directory -Force $cache | Out-Null
foreach ($source in $sources) {
    $path = Join-Path $cache $source.Name
    if (-not (Test-Path $path)) {
        Invoke-WebRequest $source.Url -OutFile $path -UserAgent 'DameviewBenchmarks/1.0'
    }

    if ((Get-FileHash $path -Algorithm SHA256).Hash -ne $source.Sha256) {
        Remove-Item $path
        throw "$($source.Name) does not match its recorded hash, so the source changed upstream."
    }
}

$out = $PSScriptRoot
function Source($name) { Join-Path $cache $name }
function Out($name) { Join-Path $out $name }
$quiet = '-hide_banner', '-loglevel', 'error', '-y'

# One photo in every still format, all from the same pixels, so formats compare fairly.
ffmpeg @quiet -i (Source 'butterfly.jpg') -vf 'scale=2560:-2:flags=lanczos' -frames:v 1 (Out 'photo.png')
ffmpeg @quiet -i (Out 'photo.png') -q:v 3 (Out 'photo.jpg')
ffmpeg @quiet -i (Out 'photo.png') -c:v libwebp -quality 85 (Out 'photo.webp')
ffmpeg @quiet -i (Out 'photo.png') -c:v libaom-av1 -crf 30 -cpu-used 4 -still-picture 1 -pix_fmt yuv420p (Out 'photo.avif')
cjxl (Out 'photo.png') (Out 'photo.jxl') --distance 1 --effort 7 --quiet

# A large camera-sized photo, in the format such photos usually come in.
ffmpeg @quiet -i (Source 'rio.jpg') -q:v 4 (Out 'large.jpg')

Copy-Item (Source 'pixel7pro.dng') (Out 'raw.dng')

# The same 24 frames in every animated format, all made from the trimmed GIF. Lossless, like
# most conversions of GIFs, and smaller than lossy for flat colors.
ffmpeg @quiet -i (Source 'gears.gif') -frames:v 24 -filter_complex '[0:v]split[a][b];[a]palettegen[p];[b][p]paletteuse' -loop 0 (Out 'animated.gif')
ffmpeg @quiet -i (Out 'animated.gif') -c:v libwebp_anim -lossless 1 -loop 0 (Out 'animated.webp')
cjxl (Out 'animated.gif') (Out 'animated.jxl') --distance 0 --effort 7 --quiet

Get-ChildItem $out -Exclude '*.ps1', '*.md' | Format-Table Name, @{ Label = 'KB'; Expression = { [int]($_.Length / 1KB) } }
