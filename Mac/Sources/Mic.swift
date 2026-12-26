import AVFoundation

final class Mic: NSObject, AVCaptureAudioDataOutputSampleBufferDelegate {
    private var session: AVCaptureSession?
    private let queue = DispatchQueue(label: "mic", qos: .userInteractive)

    static var allowed: Bool { AVCaptureDevice.authorizationStatus(for: .audio) == .authorized }
    static var all: [AVCaptureDevice] { AVCaptureDevice.DiscoverySession(deviceTypes: [.microphone, .external], mediaType: .audio, position: .unspecified).devices }

    func start() -> Bool {
        let chosen = Settings.mic.isEmpty ? nil : AVCaptureDevice(uniqueID: Settings.mic)
        guard Mic.allowed, let device = chosen ?? AVCaptureDevice.default(for: .audio), let input = try? AVCaptureDeviceInput(device: device) else {
            DispatchQueue.main.async { State.shared.problem = "The microphone did not open."; Core.shared.openSettings() }
            return false
        }
        let s = AVCaptureSession(), out = AVCaptureAudioDataOutput()
        out.audioSettings = [AVFormatIDKey: kAudioFormatLinearPCM, AVSampleRateKey: 16000, AVNumberOfChannelsKey: 1, AVLinearPCMBitDepthKey: 32, AVLinearPCMIsFloatKey: true, AVLinearPCMIsBigEndianKey: false, AVLinearPCMIsNonInterleaved: false]
        guard s.canAddInput(input), s.canAddOutput(out) else { return false }
        s.addInput(input); s.addOutput(out); out.setSampleBufferDelegate(self, queue: queue)
        s.startRunning(); session = s
        return s.isRunning
    }

    func stop() { session?.stopRunning(); session = nil }

    func captureOutput(_ output: AVCaptureOutput, didOutput buffer: CMSampleBuffer, from connection: AVCaptureConnection) {
        guard let block = CMSampleBufferGetDataBuffer(buffer) else { return }
        let bytes = CMBlockBufferGetDataLength(block); var pcm = [Float](repeating: 0, count: bytes / 4)
        guard bytes >= 4, CMBlockBufferCopyDataBytes(block, atOffset: 0, dataLength: pcm.count * 4, destination: &pcm) == noErr else { return }
        vk_heard(pcm, Int32(pcm.count))
    }
}
