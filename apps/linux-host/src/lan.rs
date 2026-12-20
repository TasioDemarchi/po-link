use crate::{handle_hello, protocol, IO_TIMEOUT};
use std::io;
use std::net::{Ipv4Addr, SocketAddr, TcpListener, UdpSocket};

const PORT: u16 = 48126;

#[derive(Clone, Copy)]
pub struct LanAddress {
    address: Ipv4Addr,
    mask: u32,
}

impl LanAddress {
    pub fn parse(input: &str) -> io::Result<Self> {
        let invalid = || {
            io::Error::new(
                io::ErrorKind::InvalidInput,
                "LAN requires a private IPv4/prefix (1-30)",
            )
        };
        let (address, prefix) = input.split_once('/').ok_or_else(invalid)?;
        let address: Ipv4Addr = address.parse().map_err(|_| invalid())?;
        let prefix: u32 = prefix.parse().map_err(|_| invalid())?;
        if !address.is_private() || !(1..=30).contains(&prefix) {
            return Err(invalid());
        }
        let mask = u32::MAX << (32 - prefix);
        let host = u32::from(address) & !mask;
        if host == 0 || host == !mask {
            return Err(invalid());
        }
        Ok(Self { address, mask })
    }

    pub fn address(&self) -> Ipv4Addr {
        self.address
    }

    pub fn contains(&self, peer: SocketAddr) -> bool {
        match peer.ip() {
            std::net::IpAddr::V4(ip) => {
                ip.is_private()
                    && (u32::from(ip) & self.mask) == (u32::from(self.address) & self.mask)
                    && u32::from(ip) & !self.mask != 0
                    && u32::from(ip) & !self.mask != !self.mask
            }
            _ => false,
        }
    }
}

pub struct Lan {
    scope: LanAddress,
    tcp: TcpListener,
    discovery: UdpSocket,
    reply: UdpSocket,
}

impl Lan {
    pub fn bind(scope: LanAddress) -> io::Result<Self> {
        let tcp = TcpListener::bind((scope.address, PORT))?;
        let reply = UdpSocket::bind((scope.address, PORT))?;
        let broadcast = Ipv4Addr::from(u32::from(scope.address) | !scope.mask);
        let discovery = UdpSocket::bind((broadcast, PORT))?;
        tcp.set_nonblocking(true)?;
        discovery.set_nonblocking(true)?;
        reply.set_nonblocking(true)?;
        Ok(Self {
            scope,
            tcp,
            discovery,
            reply,
        })
    }

    pub fn poll(&self) -> io::Result<()> {
        let mut data = [0; 4098];
        match self.discovery.recv_from(&mut data) {
            Ok((length, peer))
                if self.scope.contains(peer)
                    && length <= 4097
                    && data.get(length.wrapping_sub(1)) == Some(&b'\n') =>
            {
                let response = protocol::handle(&data[..length - 1]);
                if response["type"] == "hello" {
                    let _ = self.reply.send_to(format!("{response}\n").as_bytes(), peer);
                }
            }
            Ok(_) => {}
            Err(error) if error.kind() == io::ErrorKind::WouldBlock => {}
            Err(error) => return Err(error),
        }
        match self.tcp.accept() {
            Ok((stream, peer)) if self.scope.contains(peer) => {
                stream.set_read_timeout(Some(IO_TIMEOUT))?;
                stream.set_write_timeout(Some(IO_TIMEOUT))?;
                if let Err(error) = handle_hello(stream) {
                    eprintln!("LAN connection failed: {}", error.kind());
                }
            }
            Ok(_) => {}
            Err(error) if error.kind() == io::ErrorKind::WouldBlock => {}
            Err(error) => return Err(error),
        }
        Ok(())
    }
}
