# The Homebrew cask for Pdfmark. It lives in the satheez/homebrew-tap repository as Casks/pdfmark.rb;
# this copy is the template. After each release, put the new version and the sha256 from
# Pdfmark-<version>-mac.zip.sha256 here and in the tap.
cask "pdfmark" do
  version "0.1.0"
  sha256 "0ca10f3924a3e784fcf53acf8ae1d9ab78ddccbefcbe0468676938c3f78be5b8"

  url "https://github.com/satheez/pdfmark/releases/download/v#{version}/Pdfmark-#{version}-mac.zip"
  name "Pdfmark"
  desc "Free, offline PDF toolkit: merge, split, compress, sign, fill and more"
  homepage "https://github.com/satheez/pdfmark"

  livecheck do
    url :url
    strategy :github_latest
  end

  depends_on macos: ">= :sonoma"

  app "Pdfmark.app"

  zap trash: [
    "~/Library/Preferences/dev.satheez.pdfmark.plist",
    "~/Library/Saved Application State/dev.satheez.pdfmark.savedState",
  ]

  caveats <<~EOS
    Pdfmark isn't registered with Apple's paid developer program, so the first time you open it
    macOS asks you to confirm. Open System Settings > Privacy & Security and click Open Anyway
    next to Pdfmark.
  EOS
end
