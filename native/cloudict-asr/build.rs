// SPDX-License-Identifier: GPL-3.0-or-later
//! Gives the Windows executable a name, publisher and version, which an unsigned program that
//! opens the microphone needs if antivirus software is to tell what it is.

fn main() {
    println!("cargo:rerun-if-changed=build.rs");

    #[cfg(windows)]
    {
        let mut resource = winresource::WindowsResource::new();
        resource
            .set("ProductName", "Cloudict")
            .set("CompanyName", "Cloudtart")
            .set("FileDescription", "Cloudict on-device speech recognition")
            .set("LegalCopyright", "GPL-3.0-or-later. https://github.com/farshad-zamani/cloudict")
            .set("OriginalFilename", "cloudict-asr.exe");
        if let Err(error) = resource.compile() {
            println!("cargo:warning=no version resource: {error}");
        }
    }
}
