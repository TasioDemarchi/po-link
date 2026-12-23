//! An isolated Wayland data-control compositor and a peer using the actual
//! clipboard framing. No graphical session or system clipboard is modified.
use super::*;
use std::{
    os::fd::OwnedFd,
    os::unix::net::UnixStream,
    path::PathBuf,
    sync::{
        atomic::{AtomicBool, Ordering},
        Arc, Mutex,
    },
};
use wayland_protocols::ext::data_control::v1::server::{
    ext_data_control_device_v1 as device, ext_data_control_manager_v1 as manager,
    ext_data_control_offer_v1 as offer,
};
use wayland_server::{
    protocol::wl_seat, Client, DataInit, Dispatch, Display, DisplayHandle, GlobalDispatch,
    ListeningSocket, New, Resource,
};

#[derive(Clone, Copy)]
struct Selection {
    bytes: &'static [u8],
    mime: &'static str,
    sensitive: bool,
}

const BASELINE: Selection = Selection {
    bytes: b"synthetic pre-existing selection",
    mime: MIME_TEXT,
    sensitive: false,
};
const PUBLIC: Selection = Selection {
    bytes: b"synthetic public copy",
    mime: MIME_TEXT,
    sensitive: false,
};
const SECRET: Selection = Selection {
    bytes: b"synthetic sensitive selection",
    mime: MIME_TEXT,
    sensitive: true,
};
const NEXT: Selection = Selection {
    bytes: b"synthetic next public copy",
    mime: MIME_TEXT,
    sensitive: false,
};
const RECEIVER: &str = "synthetic receiver clipboard";

struct Scenario {
    selection: Option<Selection>,
    replace_during_capture: bool,
    replacement_pending: bool,
    timeout_next: bool,
    timed_out_reads: usize,
    replacements: usize,
    replaced_offer_reads: usize,
    sensitive_reads: usize,
}

struct OfferData {
    selection: Selection,
    device: device::ExtDataControlDeviceV1,
    replaced: bool,
}

struct Compositor {
    scenario: Arc<Mutex<Scenario>>,
    stalled: Option<OwnedFd>,
}

impl Compositor {
    fn advertise(
        &self,
        client: &Client,
        handle: &DisplayHandle,
        device: &device::ExtDataControlDeviceV1,
        selection: Selection,
        replaced: bool,
    ) {
        let offer = client
            .create_resource::<offer::ExtDataControlOfferV1, _, Self>(
                handle,
                1,
                OfferData {
                    selection,
                    device: device.clone(),
                    replaced,
                },
            )
            .unwrap();
        device.data_offer(&offer);
        offer.offer(selection.mime.into());
        if selection.mime == MIME_PNG {
            offer.offer(MIME_TEXT.into());
        }
        if selection.sensitive {
            offer.offer("x-kde-passwordManagerHint".into());
        }
        device.selection(Some(&offer));
    }
}

impl GlobalDispatch<wl_seat::WlSeat, ()> for Compositor {
    fn bind(
        _: &mut Self,
        _: &DisplayHandle,
        _: &Client,
        resource: New<wl_seat::WlSeat>,
        _: &(),
        init: &mut DataInit<'_, Self>,
    ) {
        let seat = init.init(resource, ());
        seat.capabilities(wl_seat::Capability::empty());
        if seat.version() >= 2 {
            seat.name("seat0".into());
        }
    }
}
impl Dispatch<wl_seat::WlSeat, ()> for Compositor {
    fn request(
        _: &mut Self,
        _: &Client,
        _: &wl_seat::WlSeat,
        _: wl_seat::Request,
        _: &(),
        _: &DisplayHandle,
        _: &mut DataInit<'_, Self>,
    ) {
    }
}
impl GlobalDispatch<manager::ExtDataControlManagerV1, ()> for Compositor {
    fn bind(
        _: &mut Self,
        _: &DisplayHandle,
        _: &Client,
        resource: New<manager::ExtDataControlManagerV1>,
        _: &(),
        init: &mut DataInit<'_, Self>,
    ) {
        init.init(resource, ());
    }
}
impl Dispatch<manager::ExtDataControlManagerV1, ()> for Compositor {
    fn request(
        state: &mut Self,
        client: &Client,
        _: &manager::ExtDataControlManagerV1,
        request: manager::Request,
        _: &(),
        handle: &DisplayHandle,
        init: &mut DataInit<'_, Self>,
    ) {
        if let manager::Request::GetDataDevice { id, .. } = request {
            let device = init.init(id, ());
            let (selection, replaced) = {
                let mut scenario = state.scenario.lock().unwrap();
                let replaced = std::mem::take(&mut scenario.replace_during_capture);
                if replaced {
                    scenario.replacement_pending = true;
                } else if std::mem::take(&mut scenario.replacement_pending) {
                    // The old reader has finished inspecting formats and opens
                    // a second connection for bytes: switch before its offer.
                    scenario.selection = Some(SECRET);
                    scenario.replacements += 1;
                }
                (scenario.selection, replaced)
            };
            if let Some(selection) = selection {
                state.advertise(client, handle, &device, selection, replaced);
            } else {
                device.selection(None);
            }
        }
    }
}
impl Dispatch<device::ExtDataControlDeviceV1, ()> for Compositor {
    fn request(
        _: &mut Self,
        _: &Client,
        _: &device::ExtDataControlDeviceV1,
        _: device::Request,
        _: &(),
        _: &DisplayHandle,
        _: &mut DataInit<'_, Self>,
    ) {
    }
}
impl Dispatch<offer::ExtDataControlOfferV1, OfferData> for Compositor {
    fn request(
        state: &mut Self,
        client: &Client,
        _: &offer::ExtDataControlOfferV1,
        request: offer::Request,
        data: &OfferData,
        handle: &DisplayHandle,
        _: &mut DataInit<'_, Self>,
    ) {
        if let offer::Request::Receive { fd, .. } = request {
            let stall = {
                let mut scenario = state.scenario.lock().unwrap();
                if data.selection.sensitive {
                    scenario.sensitive_reads += 1;
                }
                if data.replaced {
                    // The single-offer reader has inspected the public formats
                    // and requests its bytes: replace at this exact boundary.
                    assert!(std::mem::take(&mut scenario.replacement_pending));
                    scenario.selection = Some(SECRET);
                    scenario.replacements += 1;
                    scenario.replaced_offer_reads += 1;
                }
                let stall = std::mem::take(&mut scenario.timeout_next);
                if stall {
                    scenario.timed_out_reads += 1;
                }
                stall
            };
            if stall {
                // The source never closes this fd until a later request. Both
                // real wl-paste and the new adapter must hit their deadline.
                state.stalled = Some(fd);
                return;
            }
            state.stalled.take();
            if data.replaced {
                state.advertise(client, handle, &data.device, SECRET, false);
            }
            // An in-flight old offer can still yield its original public bytes.
            // A fresh connection, in contrast, would read the secret.
            let _ = fs::File::from(fd).write_all(data.selection.bytes);
        }
    }
}

struct Fixture {
    _directory: tempfile::TempDir,
    socket: PathBuf,
    scenario: Arc<Mutex<Scenario>>,
    stop: Arc<AtomicBool>,
    worker: Option<JoinHandle<()>>,
}

impl Fixture {
    fn new(timeout_next: bool) -> Self {
        let directory = tempfile::tempdir().unwrap();
        let socket = directory.path().join("wayland-test");
        let listener = ListeningSocket::bind_absolute(socket.clone()).unwrap();
        let mut display = Display::<Compositor>::new().unwrap();
        let mut handle = display.handle();
        handle.create_global::<Compositor, wl_seat::WlSeat, _>(7, ());
        handle.create_global::<Compositor, manager::ExtDataControlManagerV1, _>(1, ());
        let scenario = Arc::new(Mutex::new(Scenario {
            selection: Some(BASELINE),
            replace_during_capture: false,
            replacement_pending: false,
            timeout_next,
            timed_out_reads: 0,
            replacements: 0,
            replaced_offer_reads: 0,
            sensitive_reads: 0,
        }));
        let stop = Arc::new(AtomicBool::new(false));
        let mut state = Compositor {
            scenario: scenario.clone(),
            stalled: None,
        };
        let running = stop.clone();
        let worker = thread::spawn(move || {
            while !running.load(Ordering::Relaxed) {
                while let Some(client) = listener.accept().unwrap() {
                    handle.insert_client(client, Arc::new(())).unwrap();
                }
                display.dispatch_clients(&mut state).unwrap();
                display.flush_clients().unwrap();
                thread::sleep(Duration::from_millis(1));
            }
        });
        Self {
            _directory: directory,
            socket,
            scenario,
            stop,
            worker: Some(worker),
        }
    }

    fn peer(&self) -> Peer {
        self.peer_with_apply(|_| panic!("unexpected incoming clipboard"))
    }

    fn peer_with_apply(&self, apply: impl FnMut(&Item) -> io::Result<()> + Send + 'static) -> Peer {
        let (client, mut host) = UnixStream::pair().unwrap();
        client
            .set_read_timeout(Some(Duration::from_secs(10)))
            .unwrap();
        client
            .set_write_timeout(Some(Duration::from_secs(10)))
            .unwrap();
        let socket = self.socket.clone();
        let worker = thread::spawn(move || {
            synchronize(
                &mut host,
                || wayland::read_selection_at(Some(&socket)),
                apply,
                || true,
            )
        });
        Peer {
            client,
            worker: Some(worker),
        }
    }

    fn select(&self, selection: Selection) {
        self.scenario.lock().unwrap().selection = Some(selection);
    }
}
impl Drop for Fixture {
    fn drop(&mut self) {
        self.stop.store(true, Ordering::Relaxed);
        self.worker.take().unwrap().join().unwrap();
    }
}

struct Peer {
    client: UnixStream,
    worker: Option<JoinHandle<io::Result<()>>>,
}
impl Peer {
    fn round(&mut self) -> io::Result<Option<Item>> {
        self.exchange(None)
    }

    fn exchange(&mut self, item: Option<&Item>) -> io::Result<Option<Item>> {
        write_frame(&mut self.client, item)?;
        read_frame(&mut self.client)
    }

    fn close(&mut self) -> io::Result<()> {
        let _ = self.client.shutdown(Shutdown::Both);
        self.worker.take().unwrap().join().unwrap()
    }
}
impl Drop for Peer {
    fn drop(&mut self) {
        if self.worker.is_some() {
            let _ = self.close();
        }
    }
}

fn receive(receiver: &mut Vec<u8>, reply: Option<Item>) {
    if let Some(item) = reply {
        *receiver = item.bytes;
    }
}

#[test]
fn public_offer_replaced_by_sensitive_during_capture() {
    let fixture = Fixture::new(false);
    let mut peer = fixture.peer();
    assert_eq!(peer.round().unwrap(), None); // ready
    let mut receiver = RECEIVER.as_bytes().to_vec();
    {
        let mut scenario = fixture.scenario.lock().unwrap();
        scenario.selection = Some(PUBLIC);
        scenario.replace_during_capture = true;
    }
    match peer.round() {
        Ok(reply) => receive(&mut receiver, reply),
        Err(_) => {
            assert_eq!(peer.close().unwrap_err().kind(), io::ErrorKind::Interrupted);
            peer = fixture.peer();
            assert_eq!(peer.round().unwrap(), None); // rebaseline sensitive selection
        }
    }
    assert_eq!(
        receiver,
        RECEIVER.as_bytes(),
        "a replaced offer modified the receiver"
    );
    assert_eq!(fixture.scenario.lock().unwrap().replacements, 1);
    assert_eq!(fixture.scenario.lock().unwrap().replaced_offer_reads, 1);
    assert_eq!(fixture.scenario.lock().unwrap().sensitive_reads, 0);
    receive(&mut receiver, peer.round().unwrap());
    assert_eq!(receiver, RECEIVER.as_bytes());
    fixture.select(NEXT);
    receive(&mut receiver, peer.round().unwrap());
    assert_eq!(receiver, NEXT.bytes);
}

#[test]
fn initial_timeout_cannot_replay_preexisting_selection() {
    let fixture = Fixture::new(true);
    let mut peer = fixture.peer();
    let mut receiver = RECEIVER.as_bytes().to_vec();
    let initial_ready = peer.round();
    let failed_before_ready = initial_ready.is_err();
    match initial_ready {
        Ok(reply) => receive(&mut receiver, reply),
        Err(_) => {
            assert_eq!(peer.close().unwrap_err().kind(), io::ErrorKind::TimedOut);
            peer = fixture.peer();
            assert_eq!(peer.round().unwrap(), None); // reliable baseline
        }
    }
    assert_eq!(fixture.scenario.lock().unwrap().timed_out_reads, 1);
    // The source is now readable again, with the exact same pre-existing copy.
    receive(&mut receiver, peer.round().unwrap());
    assert_eq!(
        receiver,
        RECEIVER.as_bytes(),
        "the initial failed read replayed old data"
    );
    assert!(
        failed_before_ready,
        "a failed initial read was acknowledged"
    );
    fixture.select(NEXT);
    receive(&mut receiver, peer.round().unwrap());
    assert_eq!(receiver, NEXT.bytes);
}

#[test]
fn explicit_empty_baseline_and_png_copy() {
    const PNG: &[u8] = &[
        137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82, 0, 0, 0, 1, 0, 0, 0, 1, 8, 2,
        0, 0, 0, 144, 119, 83, 222, 0, 0, 0, 12, 73, 68, 65, 84, 120, 156, 99, 96, 100, 98, 6, 0,
        0, 14, 0, 7, 215, 111, 228, 120, 0, 0, 0, 0, 73, 69, 78, 68, 174, 66, 96, 130,
    ];
    let fixture = Fixture::new(false);
    fixture.scenario.lock().unwrap().selection = None;
    let mut peer = fixture.peer();
    assert_eq!(peer.round().unwrap(), None); // explicit empty baseline is ready
    assert_eq!(peer.round().unwrap(), None);
    fixture.select(Selection {
        bytes: PNG,
        mime: MIME_PNG,
        sensitive: false,
    });
    assert_eq!(
        peer.round().unwrap(),
        Some(Item::new(2, PNG.to_vec()).unwrap())
    );
    assert_eq!(peer.round().unwrap(), None); // no duplicate
}

#[test]
fn oversized_local_png_keeps_channel_ready_for_incoming_text() {
    // Valid 8192 × 5000, one-bit grayscale PNG; synthetic black pixels.
    const PNG: &[u8] = include_bytes!("fixtures/oversized-8192x5000.png");
    assert!(PNG.len() < MAX_BYTES);
    // The same oversized PNG must still be rejected from the network.
    let mut wire = vec![2];
    wire.extend_from_slice(&(PNG.len() as u32).to_be_bytes());
    wire.extend_from_slice(PNG);
    assert_eq!(
        read_frame(&mut wire.as_slice()).unwrap_err().kind(),
        io::ErrorKind::InvalidData
    );

    let fixture = Fixture::new(false);
    fixture.select(Selection {
        bytes: PNG,
        mime: MIME_PNG,
        sensitive: false,
    });
    let scenario = fixture.scenario.clone();
    let mut peer = fixture.peer_with_apply(move |item| {
        // Model application to the isolated clipboard; the test never replaces
        // the PNG manually. Only the host's incoming-frame path gets here.
        assert_eq!(item.kind, 1);
        assert_eq!(item.bytes, NEXT.bytes);
        let mut scenario = scenario.lock().unwrap();
        assert_eq!(scenario.selection.unwrap().bytes, PNG);
        scenario.selection = Some(NEXT);
        Ok(())
    });
    let mut receiver = RECEIVER.as_bytes().to_vec();
    match peer.round() {
        Ok(reply) => assert_eq!(reply, None, "expected readiness without an item"),
        Err(error) => {
            let host_error = peer.close().unwrap_err();
            panic!("channel closed before ready: peer {error:?}; host {host_error:?}");
        }
    }
    // Repeated captures of the still-selected image do not transmit anything.
    for _ in 0..2 {
        receive(&mut receiver, peer.round().unwrap());
        assert_eq!(receiver, RECEIVER.as_bytes());
        assert_eq!(
            fixture.scenario.lock().unwrap().selection.unwrap().bytes,
            PNG
        );
    }
    // Incoming text is applied via the same connection, without reconnection.
    let text = Item::new(1, NEXT.bytes.to_vec()).unwrap();
    assert_eq!(peer.exchange(Some(&text)).unwrap(), None);
    assert_eq!(
        fixture.scenario.lock().unwrap().selection.unwrap().bytes,
        NEXT.bytes
    );
    assert_eq!(peer.round().unwrap(), None); // no echo
    assert_eq!(receiver, RECEIVER.as_bytes());
}
