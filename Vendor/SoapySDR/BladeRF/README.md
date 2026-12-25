# BladeRF

- `bladeRF.dll`: libbladeRF 2.6.0, 64-bit, copied from the bladeRF installer for Windows by Nuand
  (`C:\Program Files\bladeRF\x64`), LGPL-2.1. It uses the `libusb-1.0.dll` in the folder of SkyRoof.
- `bladeRFSupport.dll`: the SoapySDR driver module, LGPL-2.1, built without changes from
  [SoapyBladeRF](https://github.com/pothosware/SoapyBladeRF), commit
  `14c165ff998742b6eb2274ceaf170052714aa79d`, with Visual Studio 2022 for SoapySDR 0.8.1 (ABI 0.8) and
  the headers of libbladeRF 2.6.0.

SkyRoof hides the driver settings that write to the flash memory of the radio, see `BladeRfSettings` in
`SkyRoof/SDR/SoapySdrDeviceInfo.cs`. Check that list when the module is updated.
