use crate::{handle_hello, protocol, IO_TIMEOUT};
use std::io;
use std::net::{Ipv4Addr, SocketAddr, TcpListener, UdpSocket};
use std::path::PathBuf;

const PORT: u16 = 48126;

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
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

    pub fn parse_list(input: &str) -> io::Result<Vec<Self>> {
        input.split(',').map(Self::parse).collect()
    }

    // Only explicitly configured addresses on up interfaces are eligible.
    pub fn assigned() -> io::Result<Vec<Self>> {
        let mut list = std::ptr::null_mut();
        if unsafe { libc::getifaddrs(&mut list) } != 0 {
            return Err(io::Error::last_os_error());
        }
        let mut scopes = Vec::new();
        let mut item = list;
        while !item.is_null() {
            // SAFETY: getifaddrs owns the list until freeifaddrs below.
            let entry = unsafe { &*item };
            if !entry.ifa_addr.is_null()
                && !entry.ifa_netmask.is_null()
                && entry.ifa_flags & (libc::IFF_UP | libc::IFF_RUNNING) as u32
                    == (libc::IFF_UP | libc::IFF_RUNNING) as u32
                && unsafe { (*entry.ifa_addr).sa_family } == libc::AF_INET as u16
                && unsafe { (*entry.ifa_netmask).sa_family } == libc::AF_INET as u16
            {
                let address = unsafe { &*entry.ifa_addr.cast::<libc::sockaddr_in>() };
                let netmask = unsafe { &*entry.ifa_netmask.cast::<libc::sockaddr_in>() };
                scopes.push(Self {
                    address: Ipv4Addr::from(address.sin_addr.s_addr.to_ne_bytes()),
                    mask: u32::from_be_bytes(netmask.sin_addr.s_addr.to_ne_bytes()),
                });
            }
            item = entry.ifa_next;
        }
        unsafe { libc::freeifaddrs(list) };
        Ok(scopes)
    }

    pub fn select(configured: &[Self], assigned: &[Self]) -> io::Result<Self> {
        configured
            .iter()
            .copied()
            .find(|scope| assigned.contains(scope))
            .ok_or_else(|| {
                io::Error::new(
                    io::ErrorKind::AddrNotAvailable,
                    "No configured LAN address is available",
                )
            })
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
    discovery_hidden: Option<PathBuf>,
}

impl Lan {
    pub fn bind(scope: LanAddress, discovery_hidden: Option<PathBuf>) -> io::Result<Self> {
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
            discovery_hidden,
        })
    }

    pub fn poll(&self) -> io::Result<()> {
        let mut data = [0; 4098];
        match self.discovery.recv_from(&mut data) {
            Ok((length, peer))
                if self.scope.contains(peer)
                    && is_published(self.discovery_hidden.as_deref())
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

fn is_published(hidden: Option<&std::path::Path>) -> bool {
    hidden.is_none_or(|path| {
        std::fs::symlink_metadata(path).is_err_and(|error| error.kind() == io::ErrorKind::NotFound)
    })
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn select_only_configured_available_addresses() {
        let configured = LanAddress::parse_list("192.168.68.59/22,192.168.68.58/22").unwrap();
        let unrelated = LanAddress::parse("192.168.68.60/22").unwrap();
        let wrong_prefix = LanAddress::parse("192.168.68.58/24").unwrap();
        assert_eq!(
            LanAddress::select(&configured, &[configured[1], configured[0]]).unwrap(),
            configured[0]
        );
        assert_eq!(
            LanAddress::select(&configured, &[unrelated, configured[1]]).unwrap(),
            configured[1]
        );
        assert!(LanAddress::select(&configured, &[unrelated, wrong_prefix]).is_err());
        assert!(LanAddress::parse_list("192.168.68.58/22,0.0.0.0/0").is_err());
    }

    #[test]
    fn publication_is_local_and_persistent() {
        let directory = tempfile::tempdir().unwrap();
        let marker = directory.path().join("discovery-hidden");
        assert!(is_published(Some(&marker)));
        std::fs::write(&marker, "").unwrap();
        assert!(!is_published(Some(&marker)));
        std::fs::remove_file(&marker).unwrap();
        assert!(is_published(Some(&marker)));
        assert!(is_published(None));
    }
}
