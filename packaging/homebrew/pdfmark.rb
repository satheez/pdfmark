# The Homebrew cask for Pdfmark. It lives in the satheez/homebrew-tap repository as Casks/pdfmark.rb;
# this copy is the template. After each release is published, put the new version and the sha256 from
# the published Pdfmark-<version>-mac.zip.sha256 here and in the tap.
cask "pdfmark" do
  version "0.2.0"
  sha256 "4dd31ebcc6e4b7fb4d808d518ddf8776d3180d36f0c8f1b1c4bbea6ce754d8cd"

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
